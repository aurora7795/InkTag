using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Writers;
using SharpCompress.Writers.Zip;
using InkTag.Core.Backup;
using InkTag.Core.Exceptions;
using InkTag.Core.IO;
using InkTag.Core.Logging;

namespace InkTag.Core;

/// <summary>
/// Internal service responsible for extracting, modifying, repacking, and atomically swapping
/// comic archives with robust .bak rollback guarantees, integrity validation, and zip-slip protection.
/// </summary>
internal static class ArchiveSwapService
{
    /// <summary>
    /// Returns a hidden, uniquely named path in the same directory as <paramref name="targetPath"/>.
    /// Staging on the target's own volume keeps the final swap a rename instead of a cross-device copy.
    /// </summary>
    internal static string CreateStagingPath(string targetPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(targetPath))!, $".{Guid.NewGuid():N}.inktag-tmp");

    /// <summary>
    /// Replaces <paramref name="sourcePath"/> with the staged archive at <paramref name="targetPath"/>.
    /// The original is only removed once the new archive is in place, and is untouched if this throws.
    /// </summary>
    internal static void SwapIntoPlace(string stagedPath, string sourcePath, string targetPath)
    {
        // Get the archive onto disk before the rename makes it the only copy
        using (var staged = new FileStream(stagedPath, FileMode.Open, FileAccess.ReadWrite))
        {
            staged.Flush(flushToDisk: true);
        }

        if (!sourcePath.Equals(targetPath, StringComparison.OrdinalIgnoreCase))
        {
            // CBR -> CBZ: both files exist until the new one is complete
            File.Move(stagedPath, targetPath);
            try
            {
                File.Delete(sourcePath);
            }
            catch
            {
                File.Delete(targetPath);
                throw;
            }
            return;
        }

        try
        {
            File.Move(stagedPath, targetPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(stagedPath) && File.Exists(targetPath))
        {
            // Some network mounts (e.g. GVFS FTP) cannot rename over an existing file: move it aside first
            AppLogger.LogDebug($"Overwriting rename failed for '{targetPath}' ({ex.Message}). Retrying via .bak file.");
            string backupPath = $"{targetPath}.{Guid.NewGuid():N}.bak";
            File.Move(targetPath, backupPath);
            try
            {
                File.Move(stagedPath, targetPath);
            }
            catch
            {
                File.Move(backupPath, targetPath, overwrite: true);
                throw;
            }
            try { File.Delete(backupPath); } catch (Exception cleanupEx) { AppLogger.LogDebug($"Backup cleanup notice: {cleanupEx.Message}"); }
        }
    }

    /// <summary>
    /// Safely performs an in-place metadata edit on a comic archive (.cbz / .cbr).
    /// Converts CBR archives to CBZ format on save.
    /// </summary>
    public static void EditMetadata(
        string filePath,
        Action<ComicInfo> editAction,
        string? batchJobId = null,
        string? changeReason = null,
        string? coverDHash = null,
        string? matchedThumbnailUrl = null,
        double? matchConfidence = null,
        double? visualSimilarity = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(editAction);
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Comic file not found: {filePath}", filePath);
        }

        string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        string? tempCbzPath = null;
        string originalExtension = Path.GetExtension(filePath) ?? "";
        string targetPath = originalExtension.Equals(".cbr", StringComparison.OrdinalIgnoreCase) 
            ? Path.ChangeExtension(filePath, ".cbz") 
            : filePath;

        if (!targetPath.Equals(filePath, StringComparison.OrdinalIgnoreCase) && File.Exists(targetPath))
        {
            throw new IOException($"Cannot convert '{Path.GetFileName(filePath)}' to CBZ because '{Path.GetFileName(targetPath)}' already exists on disk.");
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 1. Extract the archive contents safely while preserving directory hierarchies
            ArchiveSecurity.SafeExtractArchive(filePath, tempDir, cancellationToken);

            // 2. Find and deserialize / create ComicInfo.xml
            string? existingXmlFile = Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories)
                .FirstOrDefault(f => Path.GetFileName(f).Equals("ComicInfo.xml", StringComparison.OrdinalIgnoreCase));

            string? originalXmlContent = null;
            if (existingXmlFile != null)
            {
                try
                {
                    // Validate the XML against the official schema before deserialization (logs warnings)
                    ComicInfoXmlSanitizer.ValidateXml(existingXmlFile);
                }
                catch (Exception ex)
                {
                    AppLogger.LogWarning($"Failed to validate existing ComicInfo.xml during edit: {ex.Message}.");
                }
                originalXmlContent = File.ReadAllText(existingXmlFile);

                // If existing XML was in a subfolder or different case, remove it so clean root ComicInfo.xml is written
                if (!existingXmlFile.Equals(Path.Combine(tempDir, "ComicInfo.xml"), StringComparison.Ordinal))
                {
                    try
                    {
                        File.Delete(existingXmlFile);
                    }
                    catch (Exception ex)
                    {
                        AppLogger.LogDebug($"Failed to clean up legacy ComicInfo.xml at '{existingXmlFile}': {ex.Message}");
                    }
                }
            }

            // Repacking drops the zip comment, so legacy tags stored there are folded in here
            var (comicInfo, snapshotXml) = ComicArchiveHandler.LoadForEdit(filePath, originalXmlContent, cancellationToken);

            // Create automated pre-write metadata backup snapshot with provenance
            try
            {
                var backupService = new MetadataBackupService();
                backupService.CreateBackup(
                    filePath,
                    snapshotXml,
                    "EditMetadata",
                    batchJobId: batchJobId,
                    coverDHash: coverDHash,
                    matchedThumbnailUrl: matchedThumbnailUrl,
                    matchConfidence: matchConfidence,
                    visualSimilarity: visualSimilarity,
                    changeReason: changeReason);
            }
            catch (Exception ex)
            {
                AppLogger.LogWarning($"Pre-write metadata backup failed for '{filePath}': {ex.Message}");
            }

            // Clean up legacy ComicBookInfo.json files so the repacked archive contains only ComicInfo.xml
            foreach (var legacyCbiFile in Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(f).Equals("ComicBookInfo.json", StringComparison.OrdinalIgnoreCase) ||
                            Path.GetFileName(f).Equals("ComicBookInfo", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    File.Delete(legacyCbiFile);
                }
                catch (Exception ex)
                {
                    AppLogger.LogDebug($"Failed to delete legacy CBI file '{legacyCbiFile}': {ex.Message}");
                }
            }

            // Apply caller modifications
            editAction(comicInfo);

            // Serialize back to clean XML in root of temp directory
            string xmlPath = Path.Combine(tempDir, "ComicInfo.xml");
            if (File.Exists(xmlPath))
            {
                File.SetAttributes(xmlPath, File.GetAttributes(xmlPath) & ~FileAttributes.ReadOnly);
            }
            using (FileStream fs = new FileStream(xmlPath, FileMode.Create, FileAccess.Write))
            {
                ComicInfoXmlSanitizer.SerializeComicInfo(comicInfo, fs);
            }

            // 3. Safe repack: Repack into a temporary archive next to the target
            tempCbzPath = CreateStagingPath(targetPath);
            using (Stream stream = File.OpenWrite(tempCbzPath))
            using (var writer = new ZipWriter(stream, new ZipWriterOptions(CompressionType.Deflate)))
            {
                foreach (var file in Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string entryName = Path.GetRelativePath(tempDir, file).Replace('\\', '/');
                    writer.Write(entryName, file);
                }
            }

            // 4. Validate the repackaged temp archive
            FileInfo tempCbzInfo = new FileInfo(tempCbzPath);
            if (!tempCbzInfo.Exists || tempCbzInfo.Length == 0)
            {
                var corruptEx = new InvalidDataException("Generated temporary archive is empty or invalid.");
                throw new ComicArchiveCorruptException(corruptEx.Message, tempCbzPath, corruptEx);
            }

            using (Stream stream = File.OpenRead(tempCbzPath))
            using (var archive = ArchiveFactory.OpenArchive(stream))
            {
                if (!archive.Entries.Any(e => !e.IsDirectory))
                {
                    var corruptEx = new InvalidDataException("Generated temporary archive contains no entries.");
                    throw new ComicArchiveCorruptException(corruptEx.Message, tempCbzPath, corruptEx);
                }
            }

            // 5. Swap into place, then point existing backups at the new path if a CBR became a CBZ
            SwapIntoPlace(tempCbzPath, filePath, targetPath);
            tempCbzPath = null;
            MetadataBackupService.TryRecordPathMove(filePath, targetPath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch (Exception ex) { AppLogger.LogDebug($"Temp directory cleanup notice for '{tempDir}': {ex.Message}"); }
            }

            if (tempCbzPath != null && File.Exists(tempCbzPath))
            {
                try { File.Delete(tempCbzPath); } catch (Exception ex) { AppLogger.LogDebug($"Temporary zip cleanup notice for '{tempCbzPath}': {ex.Message}"); }
            }
        }
    }

    /// <summary>
    /// Asynchronously performs an in-place metadata edit on a comic archive.
    /// </summary>
    public static Task EditMetadataAsync(
        string filePath,
        Action<ComicInfo> editAction,
        string? batchJobId = null,
        string? changeReason = null,
        string? coverDHash = null,
        string? matchedThumbnailUrl = null,
        double? matchConfidence = null,
        double? visualSimilarity = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => EditMetadata(
            filePath,
            editAction,
            batchJobId,
            changeReason,
            coverDHash,
            matchedThumbnailUrl,
            matchConfidence,
            visualSimilarity,
            cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Stages updated ComicInfo.xml metadata into a temporary CBZ archive at stagedCbzPath without modifying the source archive.
    /// Preserves existing archive entries and nested directory structures.
    /// </summary>
    public static void StageMetadataXml(string filePath, string xmlContent, string stagedCbzPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(xmlContent);
        ArgumentNullException.ThrowIfNull(stagedCbzPath);
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Archive not found: '{filePath}'", filePath);
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "InkTagStage_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            ArchiveSecurity.SafeExtractArchive(filePath, tempDir, cancellationToken);

            string? existingXmlToClean = Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories)
                .FirstOrDefault(f => Path.GetFileName(f).Equals("ComicInfo.xml", StringComparison.OrdinalIgnoreCase));
            if (existingXmlToClean != null && !existingXmlToClean.Equals(Path.Combine(tempDir, "ComicInfo.xml"), StringComparison.Ordinal))
            {
                try { File.Delete(existingXmlToClean); } catch { }
            }

            // A blank snapshot means the comic had no metadata: restore that, rather than writing an empty file
            string xmlPath = Path.Combine(tempDir, "ComicInfo.xml");
            if (string.IsNullOrWhiteSpace(xmlContent))
            {
                File.Delete(xmlPath);
            }
            else
            {
                File.WriteAllText(xmlPath, xmlContent, Encoding.UTF8);
            }

            string? stagedDir = Path.GetDirectoryName(stagedCbzPath);
            if (!string.IsNullOrEmpty(stagedDir) && !Directory.Exists(stagedDir))
            {
                Directory.CreateDirectory(stagedDir);
            }

            using (Stream stream = File.OpenWrite(stagedCbzPath))
            using (var writer = new ZipWriter(stream, new ZipWriterOptions(CompressionType.Deflate)))
            {
                foreach (var file in Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string entryName = Path.GetRelativePath(tempDir, file).Replace('\\', '/');
                    writer.Write(entryName, file);
                }
            }

            FileInfo stagedInfo = new FileInfo(stagedCbzPath);
            if (!stagedInfo.Exists || stagedInfo.Length == 0)
            {
                var corruptEx = new InvalidDataException("Generated staged archive is empty or invalid.");
                throw new ComicArchiveCorruptException(corruptEx.Message, stagedCbzPath, corruptEx);
            }

            using (Stream stream = File.OpenRead(stagedCbzPath))
            using (var testArchive = ArchiveFactory.OpenArchive(stream))
            {
                if (!testArchive.Entries.Any(e => !e.IsDirectory))
                {
                    var corruptEx = new InvalidDataException("Generated staged archive contains no entries.");
                    throw new ComicArchiveCorruptException(corruptEx.Message, stagedCbzPath, corruptEx);
                }
            }
        }
        catch
        {
            if (File.Exists(stagedCbzPath))
            {
                try { File.Delete(stagedCbzPath); } catch { }
            }
            throw;
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }

    /// <summary>
    /// Replaces the embedded ComicInfo.xml in a comic archive with the provided XML string content.
    /// Preserves existing archive entries and nested directory structures.
    /// </summary>
    public static void UpdateMetadataXml(string filePath, string xmlContent, bool createBackup = true, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(xmlContent);
        cancellationToken.ThrowIfCancellationRequested();

        string originalExtension = Path.GetExtension(filePath) ?? "";
        string targetPath = originalExtension.Equals(".cbr", StringComparison.OrdinalIgnoreCase) 
            ? Path.ChangeExtension(filePath, ".cbz") 
            : filePath;

        if (!targetPath.Equals(filePath, StringComparison.OrdinalIgnoreCase) && File.Exists(targetPath))
        {
            throw new IOException($"Cannot convert '{Path.GetFileName(filePath)}' to CBZ because '{Path.GetFileName(targetPath)}' already exists on disk.");
        }

        string tempCbzPath = CreateStagingPath(targetPath);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (createBackup)
            {
                string? originalXml = null;
                try
                {
                    originalXml = ComicArchiveHandler.GetSnapshotXml(filePath);
                }
                catch { }

                try
                {
                    var backupService = new MetadataBackupService();
                    backupService.CreateBackup(filePath, originalXml, "UpdateMetadataXml");
                }
                catch (Exception ex)
                {
                    AppLogger.LogWarning($"Pre-write backup failed during UpdateMetadataXml for '{filePath}': {ex.Message}");
                }
            }

            StageMetadataXml(filePath, xmlContent, tempCbzPath, cancellationToken);

            SwapIntoPlace(tempCbzPath, filePath, targetPath);
            MetadataBackupService.TryRecordPathMove(filePath, targetPath);
        }
        finally
        {
            if (File.Exists(tempCbzPath))
            {
                try { File.Delete(tempCbzPath); } catch { }
            }
        }
    }
}
