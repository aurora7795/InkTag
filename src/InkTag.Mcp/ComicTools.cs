using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using InkTag.Core;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InkTag.Mcp;

[McpServerToolType]
public static class ComicTools
{
    private static readonly MetadataEditor _editor = new();
    private static readonly InkTag.Core.Configuration.AppSettingsService _settingsService = new();

    public static bool? ReadOnlyOverride { get; set; }
    public static List<string>? AllowedRootsOverride { get; set; }
    public static bool IsReadOnlyMode => ReadOnlyOverride ?? CheckReadOnlyEnvironment();

    private static bool CheckReadOnlyEnvironment()
    {
        string? env = Environment.GetEnvironmentVariable("INKTAG_MCP_READ_ONLY");
        return string.Equals(env, "true", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(env, "1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(env, "yes", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Validates that write operations are permitted in the current MCP server session.
    /// </summary>
    public static void EnsureWriteAccess(string operationName)
    {
        if (IsReadOnlyMode)
        {
            throw new UnauthorizedAccessException($"Access denied: Cannot perform '{operationName}' because the InkTag MCP server is running in strict READ-ONLY mode (INKTAG_MCP_READ_ONLY=true or --read-only).");
        }
    }

    /// <summary>
    /// Validates that a file or directory path is contained within the configured or default allowed roots.
    /// </summary>
    public static void ValidatePathAccess(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path cannot be null, empty, or whitespace.", nameof(path));
        }

        if (!IsPathAllowed(path))
        {
            throw new UnauthorizedAccessException($"Access denied: The path '{path}' is outside the allowed directories.");
        }
    }

    private static bool IsPathAllowed(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string fullPath = InkTag.Core.IO.ArchiveSecurity.ResolveRealPath(path);
        var allowedRoots = GetAllowedRoots();

        foreach (var root in allowedRoots)
        {
            string fullRoot = InkTag.Core.IO.ArchiveSecurity.ResolveRealPath(root)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (fullPath.Equals(fullRoot, StringComparison.OrdinalIgnoreCase) ||
                fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                fullPath.StartsWith(fullRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> GetAllowedRoots()
    {
        List<string> allowedRoots;
        if (AllowedRootsOverride != null)
        {
            allowedRoots = new List<string>(AllowedRootsOverride);
        }
        else
        {
            allowedRoots = new List<string>(_settingsService.Settings.AllowedRootPaths ?? new List<string>());
            string? envRoots = Environment.GetEnvironmentVariable("INKTAG_ALLOWED_ROOT_PATHS");
            if (!string.IsNullOrWhiteSpace(envRoots))
            {
                char[] separators = OperatingSystem.IsWindows()
                    ? new[] { ';', ',' }
                    : new[] { ';', ':', ',' };
                var parsedEnvRoots = envRoots.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                allowedRoots.AddRange(parsedEnvRoots);
            }
        }

        // If no explicit allowed roots configured, default to user profile, current directory, and temp directory
        if (allowedRoots.Count == 0)
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string currentDir = Environment.CurrentDirectory;
            string tempDir = Path.GetTempPath();

            if (!string.IsNullOrEmpty(userProfile)) allowedRoots.Add(userProfile);
            if (!string.IsNullOrEmpty(currentDir)) allowedRoots.Add(currentDir);
            if (!string.IsNullOrEmpty(tempDir)) allowedRoots.Add(tempDir);
        }

        return allowedRoots;
    }

    private static bool IsDisallowedMetadataHost(Uri uri)
    {
        string host = uri.DnsSafeHost;
        if (string.IsNullOrEmpty(host))
        {
            return true;
        }

        if (host.Equals("metadata.google.internal", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("169.254.169.254", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (System.Net.IPAddress.TryParse(host, out var ip))
        {
            byte[] bytes = ip.GetAddressBytes();
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                bytes[0] == 169 && bytes[1] == 254)
            {
                return true;
            }
        }

        return false;
    }

    [McpServerTool, Description("Reads XML metadata embedded in a CBZ or CBR archive and returns it as JSON.")]
    public static string ReadComicMetadata(
        [Description("Path to comic archive (.cbz / .cbr)")] string path)
    {
        ValidatePathAccess(path);
        var metadata = _editor.ReadMetadata(path);
        string json = JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = true });
        return $"Metadata for {Path.GetFileName(path)}:\n{json}";
    }

    [McpServerTool, Description("Updates metadata properties in a comic archive or directory using a JSON patch. Defaults to dryRun=true (preview only). Set dryRun=false to commit changes.")]
    public static string UpdateComicMetadata(
        [Description("Target file or directory path")] string path,
        [Description("Key-value property updates (e.g. {\"Writer\": \"Stan Lee\"})")] JsonElement patch,
        [Description("If true (default), previews diffs without modifying files on disk. Set dryRun=false to write changes.")] bool dryRun = true,
        [Description("If true, updates files in subdirectories recursively.")] bool recursive = false)
    {
        ValidatePathAccess(path);
        if (!dryRun)
        {
            EnsureWriteAccess("UpdateComicMetadata");
        }

        string patchJson = patch.GetRawText();
        var result = AgentOperations.UpdatePath(_editor, path, patchJson, dryRun, recursive, IsPathAllowed);

        if (!result.IsDirectory)
        {
            object resObj = (result.Warnings != null && result.Warnings.Count > 0)
                ? (object)new { path = result.TargetPath, dryRun = result.DryRun, modifiedFields = result.Diffs?.Count ?? 0, diffs = result.Diffs, warnings = result.Warnings }
                : (object)new { path = result.TargetPath, dryRun = result.DryRun, modifiedFields = result.Diffs?.Count ?? 0, diffs = result.Diffs };
            return JsonSerializer.Serialize(resObj, new JsonSerializerOptions { WriteIndented = true });
        }
        else
        {
            if (result.DryRun)
            {
                var fileDiffsForJson = result.FileDiffs?.Select(fd => new { path = fd.Path, diffs = fd.Diffs }).ToList();
                object resObj = (result.Warnings != null && result.Warnings.Count > 0)
                    ? (object)new { dryRun = true, files = fileDiffsForJson, warnings = result.Warnings }
                    : (object)new { dryRun = true, files = fileDiffsForJson };
                return JsonSerializer.Serialize(resObj, new JsonSerializerOptions { WriteIndented = true });
            }
            else
            {
                return JsonSerializer.Serialize(result.Report, new JsonSerializerOptions { WriteIndented = true });
            }
        }
    }

    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"];

    /// <summary>
    /// Identifies an image by its signature. Archive entry names are untrusted, so the extension proves nothing.
    /// </summary>
    private static string? DetectImageMimeType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "image/jpeg";
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G'])) return "image/png";
        if (bytes.StartsWith("GIF8"u8)) return "image/gif";
        if (bytes.StartsWith("BM"u8)) return "image/bmp";
        if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8)) return "image/webp";
        return null;
    }

    [McpServerTool, Description("Extracts front cover or specific page art from a comic archive for multimodal vision inspection.")]
    public static IEnumerable<ContentBlock> ExtractCoverImage(
        [Description("Path to comic archive (.cbz / .cbr)")] string path,
        [Description("0-based page index to extract (default 0 for cover)")] int pageIndex = 0,
        [Description("Optional destination path. Must be a new file with an image extension; existing files are never overwritten.")] string? outputPath = null,
        [Description("If true, returns the image itself for visual inspection")] bool returnBase64 = false)
    {
        ValidatePathAccess(path);
        bool writeFile = !string.IsNullOrEmpty(outputPath) || !returnBase64;
        if (writeFile)
        {
            EnsureWriteAccess("ExtractCoverImage");
            outputPath = string.IsNullOrEmpty(outputPath)
                ? Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}{(pageIndex > 0 ? $"_page{pageIndex + 1}" : "_cover")}.jpg")
                : outputPath;
            ValidatePathAccess(outputPath);

            if (!ImageExtensions.Contains(Path.GetExtension(outputPath), StringComparer.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Output path must end in one of: {string.Join(", ", ImageExtensions)}.", nameof(outputPath));
            }
            if (File.Exists(outputPath))
            {
                throw new IOException($"Output file '{outputPath}' already exists. Choose a new path.");
            }
        }

        byte[]? bytes = _editor.ExtractCoverImageBytes(path, pageIndex);
        if (bytes == null || bytes.Length == 0)
        {
            throw new InvalidOperationException($"Failed to extract image at page index {pageIndex}.");
        }

        string mimeType = DetectImageMimeType(bytes)
            ?? throw new InvalidDataException($"Page {pageIndex + 1} is not a recognised image.");

        if (writeFile)
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(outputPath!));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            using var output = new FileStream(outputPath!, FileMode.CreateNew, FileAccess.Write);
            output.Write(bytes);
        }

        var content = new List<ContentBlock>
        {
            new TextContentBlock
            {
                Text = writeFile ? $"Page {pageIndex + 1} extracted to: {outputPath}" : $"Page {pageIndex + 1} extracted (in-memory)"
            }
        };
        if (returnBase64)
        {
            content.Add(ImageContentBlock.FromBytes(bytes, mimeType));
        }
        return content;
    }

    [McpServerTool, Description("Removes a specific page (or provider title/intro page at index 0) from a comic archive. Defaults to dryRun=true (preview only). Set dryRun=false to commit the removal.")]
    public static string RemoveComicPage(
        [Description("Path to comic archive (.cbz / .cbr)")] string path,
        [Description("0-based page index to remove (default 0 for first page)")] int pageIndex = 0,
        [Description("If true (default), previews removal without modifying files on disk. Set dryRun=false to remove the page and repack the archive.")] bool dryRun = true)
    {
        ValidatePathAccess(path);
        if (!dryRun)
        {
            EnsureWriteAccess("RemoveComicPage");
        }

        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Comic file not found: {path}");
        }

        if (dryRun)
        {
            var entries = _editor.GetImageEntries(path);
            bool inBounds = pageIndex >= 0 && pageIndex < entries.Count;
            string? targetEntry = inBounds ? entries[pageIndex] : null;
            return JsonSerializer.Serialize(new
            {
                success = inBounds,
                dryRun = true,
                filePath = path,
                pageIndex,
                targetEntry,
                originalPageCount = entries.Count,
                finalPageCount = inBounds ? Math.Max(0, entries.Count - 1) : entries.Count,
                error = inBounds ? null : $"Page index {pageIndex} is out of bounds for archive with {entries.Count} page(s)."
            }, new JsonSerializerOptions { WriteIndented = true });
        }

        var result = _editor.RemoveArchivePages(path, new[] { pageIndex });
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Scans a directory for comic archives and checks for missing metadata fields or untagged comics.")]
    public static string ScanComics(
        [Description("Directory path to scan")] string directory,
        [Description("Fields to flag if null/empty (e.g. [\"Writer\", \"Series\"])")] string[]? missingFields = null,
        [Description("If true, scans subdirectories recursively.")] bool recursive = false,
        [Description("If true, filters and returns only untagged comics (missing ComicInfo.xml or empty Series/Title).")] bool onlyUntagged = false)
    {
        ValidatePathAccess(directory);
        var fieldsList = missingFields?.ToList() ?? new List<string>();
        var scanResult = AgentOperations.ScanDirectory(_editor, directory, fieldsList, recursive, onlyUntagged, IsPathAllowed);

        var comicsForJson = scanResult.Items.Select(item => new
        {
            path = item.Path,
            title = item.Title,
            series = item.Series,
            number = item.Number,
            year = item.Year,
            hasEmbeddedXml = item.HasEmbeddedXml,
            isUntagged = item.IsUntagged,
            missing = item.MissingFields
        }).ToList();

        return JsonSerializer.Serialize(new
        {
            directory = scanResult.Directory,
            totalFound = scanResult.TotalFound,
            untaggedCount = scanResult.UntaggedCount,
            onlyUntagged = scanResult.OnlyUntagged,
            comics = comicsForJson
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Returns the JSON Schema specification for valid ComicInfo metadata properties.")]
    public static string GetComicSchema()
    {
        return MetadataEditor.ExportJsonSchema();
    }

    [McpServerTool, Description("Searches ComicVine online database for matching comic issues.")]
    public static async Task<string> SearchExternalMetadata(
        [Description("Series title (e.g. 'The Amazing Spider-Man')")] string series,
        [Description("Issue number (e.g. '121')")] string issueNumber = "",
        [Description("Optional release year (e.g. 1973)")] int? year = null,
        [Description("Optional ComicVine API key")] string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        var settingsService = new InkTag.Core.Configuration.AppSettingsService();
        if (!string.IsNullOrEmpty(apiKey))
        {
            settingsService.Settings.ComicVineApiKey = apiKey;
        }

        using var service = new InkTag.Core.Scrapers.MetadataScraperService(settingsService);
        var query = new InkTag.Core.Scrapers.ComicSearchQuery
        {
            Series = series,
            IssueNumber = issueNumber,
            Year = year
        };

        var results = await service.SearchCandidatesAsync(query, cancellationToken);
        return JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true });
    }

    private static InkTag.Core.Scrapers.ScrapeMergeMode ParseMergeMode(string mode)
    {
        if (string.Equals(mode, "overwrite", StringComparison.OrdinalIgnoreCase))
        {
            return InkTag.Core.Scrapers.ScrapeMergeMode.OverwriteAll;
        }
        if (string.Equals(mode, "fill-missing", StringComparison.OrdinalIgnoreCase))
        {
            return InkTag.Core.Scrapers.ScrapeMergeMode.FillMissingOnly;
        }
        throw new ArgumentException($"Invalid merge mode '{mode}'. Expected 'fill-missing' or 'overwrite'.", nameof(mode));
    }

    [McpServerTool, Description("Scrapes and applies metadata from ComicVine to a local comic archive with smart intro page detection. Defaults to dryRun=true (preview only). Set dryRun=false to commit changes.")]
    public static async Task<string> ScrapeComicMetadata(
        [Description("Path to comic archive (.cbz / .cbr)")] string path,
        [Description("Merge mode: 'fill-missing' (default) or 'overwrite'")] string mode = "fill-missing",
        [Description("Optional 0-based page index to use for cover matching")] int? coverPageIndex = null,
        [Description("Whether to automatically detect provider intro pages on page 1")] bool detectIntroPage = true,
        [Description("Whether to strip detected provider intro page when saving metadata")] bool stripIntroPage = false,
        [Description("If true (default), previews updates without writing to disk. Set dryRun=false to write changes.")] bool dryRun = true,
        [Description("Optional ComicVine API key")] string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        ValidatePathAccess(path);
        var mergeMode = ParseMergeMode(mode);
        if (!dryRun)
        {
            EnsureWriteAccess("ScrapeComicMetadata");
        }

        var settingsService = new InkTag.Core.Configuration.AppSettingsService();
        if (!string.IsNullOrEmpty(apiKey))
        {
            settingsService.Settings.ComicVineApiKey = apiKey;
        }

        using var service = new InkTag.Core.Scrapers.MetadataScraperService(settingsService);
        var comic = _editor.ReadMetadata(path);
        ulong coverHash = _editor.GetCoverHash(path, coverPageIndex ?? 0);
        var result = await service.AutoScrapeComicAsync(
            comic,
            coverHash != 0 ? coverHash : null,
            path,
            enableIntroPageFallback: detectIntroPage,
            targetCoverPageIndex: coverPageIndex,
            ct: cancellationToken);

        // Report the fetched metadata merged under the requested mode; re-read after a real write.
        var reportComic = comic;
        var fetched = result.FetchedMetadata;

        if (result.Success && fetched != null)
        {
            if (!dryRun)
            {
                if (stripIntroPage && result.DetectedIntroPage)
                {
                    var stripResult = _editor.StripFirstPage(path);
                    path = stripResult.FilePath;
                    // Recompute cover hash on the new page 0 after stripping the intro page
                    ulong postStripHash = _editor.GetCoverHash(path, 0);
                    if (postStripHash != 0)
                    {
                        coverHash = postStripHash;
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                _editor.EditMetadata(
                    path,
                    existing => service.ApplyMetadata(existing, fetched, mergeMode),
                    changeReason: "Scraped ComicVine metadata",
                    coverDHash: coverHash != 0 ? coverHash.ToString("X16") : null,
                    matchedThumbnailUrl: !string.IsNullOrEmpty(result.SelectedCandidate?.SmallCoverUrl) ? result.SelectedCandidate.SmallCoverUrl : result.SelectedCandidate?.CoverUrl,
                    matchConfidence: result.SelectedCandidate?.MatchConfidence,
                    visualSimilarity: result.SelectedCandidate?.VisualSimilarity);

                reportComic = _editor.ReadMetadata(path);
            }
            else
            {
                reportComic = comic.Clone();
                service.ApplyMetadata(reportComic, fetched, mergeMode);
            }
        }

        return JsonSerializer.Serialize(new
        {
            success = result.Success,
            message = result.Message,
            detectedIntroPage = result.DetectedIntroPage,
            trueCoverPageIndex = result.TrueCoverPageIndex,
            dryRun,
            path,
            title = reportComic.Title,
            series = reportComic.Series,
            writer = reportComic.Writer
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Queues and executes a bulk scrape on a folder using smart series volume clustering, perceptual cover visual matching, and intro page fallback. Defaults to dryRun=true (preview only). Set dryRun=false to commit changes.")]
    public static async Task<string> BulkScrapeDirectory(
        [Description("Directory path containing comic archives")] string directory,
        [Description("Merge mode: 'fill-missing' (default) or 'overwrite'")] string mode = "fill-missing",
        [Description("Whether to automatically detect provider intro pages on page 1")] bool detectIntroPage = true,
        [Description("Whether to strip detected provider intro pages on save")] bool stripIntroPages = false,
        [Description("If true (default), previews updates without writing to archives on disk. Set dryRun=false to write changes.")] bool dryRun = true,
        [Description("If true, scans subdirectories recursively")] bool recursive = false,
        [Description("Optional ComicVine API key")] string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        ValidatePathAccess(directory);
        var mergeMode = ParseMergeMode(mode);
        if (!dryRun)
        {
            EnsureWriteAccess("BulkScrapeDirectory");
        }

        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"Directory not found: {directory}");
        }

        var settingsService = new InkTag.Core.Configuration.AppSettingsService();
        if (!string.IsNullOrEmpty(apiKey))
        {
            settingsService.Settings.ComicVineApiKey = apiKey;
        }

        var files = AgentOperations.CollectComicFiles(directory, recursive, IsPathAllowed);

        using var scraperService = new InkTag.Core.Scrapers.MetadataScraperService(settingsService);
        var queueService = new InkTag.Core.Scrapers.BulkScrapeQueueService(scraperService, _editor, settingsService);
        var queue = queueService.CreateQueue(files);

        var options = new InkTag.Core.Scrapers.BulkScrapeOptions
        {
            MergeMode = mergeMode,
            ConfidenceThreshold = settingsService.Settings.AutoMatchConfidenceThreshold,
            EnableSmartSeriesGrouping = true,
            EnableIntroPageFallback = detectIntroPage,
            StripDetectedIntroPages = stripIntroPages
        };

        var summaryReport = await queueService.ProcessQueueAsync(queue, options, ct: cancellationToken);
        string batchJobId = InkTag.Core.Backup.MetadataBackupService.NewBatchJobId();

        if (!dryRun)
        {
            await queueService.ApplyMatchedMetadataAsync(queue, mergeMode, stripDetectedIntroPages: stripIntroPages, batchJobId: batchJobId, ct: cancellationToken);
        }

        return JsonSerializer.Serialize(new
        {
            success = summaryReport.Failed == 0,
            batchJobId = !dryRun ? batchJobId : null,
            directory,
            dryRun,
            totalFiles = summaryReport.Total,
            matchedCount = summaryReport.Matched,
            reviewNeededCount = summaryReport.LowConfidence,
            unmatchedCount = summaryReport.Unmatched + summaryReport.Failed,
            items = summaryReport.Items.Select(i => new
            {
                file = i.FilePath,
                filename = i.Filename,
                status = i.Status.ToString(),
                matchedIssue = i.MatchedCandidate != null ? $"{i.MatchedCandidate.SeriesTitle} #{i.MatchedCandidate.IssueNumber}" : null,
                issueTitle = i.MatchedCandidate?.IssueTitle,
                visualSimilarity = i.MatchedCandidate?.VisualSimilarity,
                matchConfidence = i.MatchedCandidate?.MatchConfidence,
                detectedIntroPage = i.DetectedIntroPage,
                message = i.StatusMessage
            })
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Bulk renames comic archive files on disk based on embedded ComicInfo metadata and a customizable template pattern. Defaults to dryRun=true (preview only). Set dryRun=false to commit changes.")]
    public static string RenameComicFiles(
        [Description("Target file or directory path")] string path,
        [Description("Template pattern e.g. '{Series} #{Number:3} ({Year})' or '{Series} #{Number:3} - {Title} ({Year})'")] string template = "{Series} #{Number:3} ({Year})",
        [Description("If true, preserves scanner/release tags (e.g. (digital))")] bool preserveScanInfo = true,
        [Description("If true (default), previews rename operations without modifying files on disk. Set dryRun=false to commit renames.")] bool dryRun = true,
        [Description("If true, processes subdirectories recursively")] bool recursive = false)
    {
        ValidatePathAccess(path);
        if (!dryRun)
        {
            EnsureWriteAccess("RenameComicFiles");
        }

        var filesToProcess = AgentOperations.CollectComicFiles(path, recursive, IsPathAllowed);

        var items = filesToProcess.Select(f =>
        {
            var comic = _editor.ReadMetadata(f);
            return (FilePath: f, Comic: comic);
        }).ToList();

        var previews = InkTag.Core.Renaming.ComicFileRenamer.PreviewBatchRename(items, template, preserveScanInfo);

        if (dryRun)
        {
            return JsonSerializer.Serialize(new
            {
                success = true,
                dryRun = true,
                total = previews.Count,
                items = previews.Select(p => new
                {
                    original = p.OriginalFilePath,
                    proposed = p.ProposedFilePath,
                    hasChange = p.HasChange,
                    hasCollision = p.HasCollision,
                    error = p.ErrorMessage
                })
            }, new JsonSerializerOptions { WriteIndented = true });
        }

        var result = InkTag.Core.Renaming.ComicFileRenamer.ExecuteBatchRename(previews);

        return JsonSerializer.Serialize(new
        {
            success = true,
            total = result.Total,
            renamed = result.Renamed,
            skipped = result.Skipped,
            failed = result.Failed,
            items = result.Items.Select(p => new
            {
                original = p.OriginalFilePath,
                proposed = p.ProposedFilePath,
                renamed = p.HasChange && string.IsNullOrEmpty(p.ErrorMessage),
                error = p.ErrorMessage
            })
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Check Komga media server connection status, authentication, and list all library roots.")]
    public static async Task<string> CheckKomgaServer(
        [Description("Optional Komga server URL override (e.g. http://localhost:25600)")] string? serverUrl = null,
        [Description("Optional Komga API key override")] string? apiKey = null)
    {
        string configuredUrl = _settingsService.GetEffectiveKomgaServerUrl();
        bool isUrlOverridden = !string.IsNullOrWhiteSpace(serverUrl) &&
            !string.Equals(serverUrl.TrimEnd('/'), configuredUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

        string url = !string.IsNullOrWhiteSpace(serverUrl)
            ? serverUrl
            : configuredUrl;

        // Never forward stored Komga credentials to an untrusted serverUrl override.
        string key = !string.IsNullOrWhiteSpace(apiKey)
            ? apiKey
            : (isUrlOverridden ? string.Empty : _settingsService.GetEffectiveKomgaApiKey());
        string user = isUrlOverridden ? string.Empty : _settingsService.GetEffectiveKomgaUser();
        string password = isUrlOverridden ? string.Empty : _settingsService.GetEffectiveKomgaPassword();

        if (string.IsNullOrWhiteSpace(url))
        {
            return JsonSerializer.Serialize(new
            {
                connected = false,
                error = "Komga server URL is not configured. Set KOMGA_SERVER_URL environment variable or configure in InkTag settings."
            }, new JsonSerializerOptions { WriteIndented = true });
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsedUri) ||
            (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps) ||
            IsDisallowedMetadataHost(parsedUri))
        {
            throw new ArgumentException($"Invalid or disallowed Komga server URL: '{url}'. Only http/https URLs to non-metadata hosts are permitted.", nameof(serverUrl));
        }

        using var client = new InkTag.Core.Komga.KomgaClient(url, key, user, password);
        bool connected = await client.TestConnectionAsync();
        var libraries = connected ? await client.GetLibrariesAsync() : Array.Empty<InkTag.Core.Komga.KomgaLibraryDto>();

        return JsonSerializer.Serialize(new
        {
            connected,
            serverUrl = url,
            libraryCount = libraries.Count,
            libraries = libraries.Select(l => new
            {
                id = l.Id,
                name = l.Name,
                root = l.Root,
                scanInterval = l.ScanInterval
            })
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Trigger targeted cache invalidation and analysis on Komga for a specific file or folder, with optional StoryArc collection sync.")]
    public static async Task<string> SyncKomgaBookOrSeries(
        [Description("Local file path or folder path to synchronize with Komga")] string path,
        [Description("Optional StoryArc name to sync into Komga Collections")] string? storyArc = null)
    {
        ValidatePathAccess(path);
        EnsureWriteAccess("SyncKomgaBookOrSeries");

        var syncService = new InkTag.Core.Komga.KomgaSyncService(_settingsService);
        if (!syncService.IsConfigured)
        {
            return JsonSerializer.Serialize(new
            {
                success = false,
                error = "Komga server is not configured."
            }, new JsonSerializerOptions { WriteIndented = true });
        }

        if (File.Exists(path))
        {
            var info = _editor.ReadMetadata(path);
            if (!string.IsNullOrWhiteSpace(storyArc))
            {
                info.StoryArc = storyArc;
            }

            var report = await syncService.SyncComicFileAsync(path, info);
            return JsonSerializer.Serialize(new
            {
                success = report.IsSuccess,
                booksAnalyzed = report.BooksAnalyzed,
                seriesAnalyzed = report.SeriesAnalyzed,
                collectionsSynced = report.CollectionsSynced,
                messages = report.SuccessMessages,
                failures = report.Failures.Select(f => new { path = f.Target, error = f.Error })
            }, new JsonSerializerOptions { WriteIndented = true });
        }
        else if (Directory.Exists(path))
        {
            var files = AgentOperations.CollectComicFiles(path, recursive: false, IsPathAllowed)
                .Select(f => (FilePath: f, Info: _editor.ReadMetadata(f)))
                .ToList();

            var report = await syncService.SyncMultipleComicsAsync(files);
            return JsonSerializer.Serialize(new
            {
                success = report.IsSuccess,
                totalFiles = files.Count,
                booksAnalyzed = report.BooksAnalyzed,
                seriesAnalyzed = report.SeriesAnalyzed,
                collectionsSynced = report.CollectionsSynced,
                messages = report.SuccessMessages,
                failures = report.Failures.Select(f => new { path = f.Target, error = f.Error })
            }, new JsonSerializerOptions { WriteIndented = true });
        }

        throw new FileNotFoundException($"Path not found: '{path}'");
    }

    [McpServerTool, Description("Audit Komga library for unreadable, unsupported, or error books requiring repair or metadata tagging.")]
    public static async Task<string> AuditKomgaLibrary(
        [Description("Optional Komga library ID to filter audit")] string? libraryId = null)
    {
        using var client = new InkTag.Core.Komga.KomgaClient(_settingsService);
        if (!client.IsConfigured)
        {
            return JsonSerializer.Serialize(new
            {
                success = false,
                error = "Komga server is not configured."
            }, new JsonSerializerOptions { WriteIndented = true });
        }

        var errorBooks = await client.GetUntaggedOrErrorBooksAsync(libraryId);
        return JsonSerializer.Serialize(new
        {
            success = true,
            errorCount = errorBooks.Count,
            books = errorBooks.Select(b => new
            {
                id = b.Id,
                name = b.Name,
                seriesId = b.SeriesId,
                seriesTitle = b.SeriesTitle,
                url = b.Url,
                mediaStatus = b.Media?.Status,
                mediaComment = b.Media?.Comment
            })
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Lists automated pre-write metadata backup snapshots for comic archives.")]
    public static string ListMetadataBackups(
        [Description("Optional archive file path filter")] string? path = null,
        [Description("Maximum number of backup records to return (default: 50)")] int limit = 50)
    {
        if (!string.IsNullOrEmpty(path))
        {
            ValidatePathAccess(path);
        }

        var backupService = new InkTag.Core.Backup.MetadataBackupService();
        var backups = backupService.ListBackups(path, limit)
            .Where(b => IsPathAllowed(b.ArchivePath))
            .ToList();

        return JsonSerializer.Serialize(new
        {
            backupCount = backups.Count,
            backups = backups.Select(b => new
            {
                id = b.Id,
                archivePath = b.ArchivePath,
                originalFileName = b.OriginalFileName,
                operationType = b.OperationType,
                timestamp = b.Timestamp
            })
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Restores a comic archive's ComicInfo.xml metadata from a previous backup snapshot.")]
    public static string RestoreComicBackup(
        [Description("Path to comic archive (.cbz / .cbr)")] string path,
        [Description("Optional specific backup ID (defaults to the most recent backup for this archive)")] string? backupId = null)
    {
        ValidatePathAccess(path);
        EnsureWriteAccess("RestoreComicBackup");

        var backupService = new InkTag.Core.Backup.MetadataBackupService();
        // A snapshot can come from a comic outside the sandbox: don't copy its metadata in
        ValidatePathAccess(backupService.GetRestoreTarget(path, backupId).ArchivePath);
        bool restored = backupService.RestoreBackup(path, backupId);

        var metadata = _editor.ReadMetadata(path);

        return JsonSerializer.Serialize(new
        {
            success = restored,
            path,
            backupId,
            message = restored
                ? "Metadata successfully restored from backup snapshot."
                : "Failed to restore metadata from backup snapshot.",
            currentMetadata = new
            {
                title = metadata.Title,
                series = metadata.Series,
                number = metadata.Number,
                year = metadata.Year,
                writer = metadata.Writer
            }
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Lists recent multi-file batch jobs (e.g. bulk auto-tagging or batch operations) with affected file counts.")]
    public static string ListBatchJobs(
        [Description("Maximum number of batch records to return (default: 20)")] int limit = 20)
    {
        var backupService = new InkTag.Core.Backup.MetadataBackupService();
        var batches = backupService.ListBatchJobs(limit)
            .Select(b => b with
            {
                AffectedFiles = b.AffectedFiles.Where(IsPathAllowed).ToList()
            })
            .Where(b => b.AffectedFiles.Count > 0)
            .ToList();

        return JsonSerializer.Serialize(new
        {
            batchCount = batches.Count,
            batches = batches.Select(b => new
            {
                batchJobId = b.BatchJobId,
                timestamp = b.Timestamp,
                operationType = b.OperationType,
                totalBackups = b.TotalBackups,
                affectedFiles = b.AffectedFiles
            })
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Rolls back an entire multi-file batch job atomically using staged swaps and a recovery journal, restoring all affected comic archives to their pre-batch state with an automatic redo point.")]
    public static string RestoreBatchJob(
        [Description("Unique Batch Job ID to rollback (e.g. 'batch_20260822_123456_a4f910')")] string batchJobId)
    {
        EnsureWriteAccess("RestoreBatchJob");

        var backupService = new InkTag.Core.Backup.MetadataBackupService();
        var affectedPaths = backupService.GetBatchJobAffectedPaths(batchJobId);
        foreach (var affectedPath in affectedPaths)
        {
            ValidatePathAccess(affectedPath);
        }

        var report = backupService.RestoreBatchJob(batchJobId);

        return JsonSerializer.Serialize(new
        {
            success = report.Failed == 0,
            batchJobId = report.BatchJobId,
            redoBatchJobId = report.RedoBatchJobId,
            totalFiles = report.Total,
            restoredCount = report.Restored,
            failedCount = report.Failed,
            restoredFiles = report.RestoredFiles,
            failures = report.Failures.Select(f => new { path = f.Path, error = f.Error })
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool, Description("Retrieves deep forensic provenance details for a specific backup snapshot, including pre-write source hash, cover visual dHash, matched thumbnail URL, confidence score, and field-level diffs.")]
    public static string GetBackupProvenance(
        [Description("Backup Snapshot ID")] string backupId)
    {
        var backupService = new InkTag.Core.Backup.MetadataBackupService();
        var entry = backupService.GetBackupEntry(backupId);

        if (entry == null)
        {
            return JsonSerializer.Serialize(new
            {
                success = false,
                error = $"Backup with ID '{backupId}' was not found."
            }, new JsonSerializerOptions { WriteIndented = true });
        }

        if (!string.IsNullOrEmpty(entry.ArchivePath))
        {
            ValidatePathAccess(entry.ArchivePath);
        }

        return JsonSerializer.Serialize(new
        {
            success = true,
            id = entry.Id,
            archivePath = entry.ArchivePath,
            originalFileName = entry.OriginalFileName,
            operationType = entry.OperationType,
            timestamp = entry.Timestamp,
            batchJobId = entry.BatchJobId,
            sourceFileHash = entry.SourceFileHash,
            coverDHash = entry.CoverDHash,
            matchedThumbnailUrl = entry.MatchedThumbnailUrl,
            matchConfidence = entry.MatchConfidence,
            visualSimilarity = entry.VisualSimilarity,
            changeReason = entry.ChangeReason,
            fieldDiffs = entry.FieldDiffs
        }, new JsonSerializerOptions { WriteIndented = true });
    }
}
