using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using InkTag.Core.Configuration;
using InkTag.Core.Images;
using InkTag.Core.Logging;
using InkTag.Core.Net;
using InkTag.Core.Parsing;
using InkTag.Core.Renaming;

namespace InkTag.Core.Scrapers;

public enum BulkScrapeItemStatus
{
    Ready,
    Excluded,
    Queued,
    ExtractingCover,
    SearchingComicVine,
    ComparingVisuals,
    Matched,
    LowConfidence,
    Unmatched,
    Error,
    Saved
}

public class BulkScrapeQueueItem
{
    public string FilePath { get; set; } = string.Empty;
    public string Filename => Path.GetFileName(FilePath);
    public ComicInfo ExistingComic { get; set; } = new();
    public ComicSearchQuery ParsedQuery { get; set; } = new();
    public byte[]? LocalCoverBytes { get; set; }
    public byte[]? LocalThumbnailBytes { get; set; }
    public ulong LocalCoverHash { get; set; }
    public bool DetectedIntroPage { get; set; }
    public int TrueCoverPageIndex { get; set; }
    public byte[]? TrueCoverBytes { get; set; }
    
    public BulkScrapeItemStatus Status { get; set; } = BulkScrapeItemStatus.Ready;
    public string StatusMessage { get; set; } = "Ready";
    public string? ErrorMessage { get; set; }
    
    private ComicSearchResult? _matchedCandidate;
    public ComicSearchResult? MatchedCandidate
    {
        get => _matchedCandidate;
        set
        {
            _matchedCandidate = value;
            FetchedMetadata = null; // Belongs to the previous match
        }
    }
    public List<ComicSearchResult> Candidates { get; set; } = new();
    public ComicInfo? FetchedMetadata { get; set; }
    public bool IsSelected { get; set; } = true;

    /// <summary>
    /// True when <see cref="MatchedCandidate"/> originates from a volume the user explicitly
    /// chose (Series Search Wizard pick, "Rematch unmatched" against a chosen series, or a
    /// manually confirmed match). Publisher/Imprint — which are volume attributes — are only
    /// written on save for such items: automatic ranking cannot reliably distinguish publisher
    /// editions because licensed reprints frequently share near-identical cover art, and a
    /// confident-but-wrong volume would inject a confidently-wrong Publisher.
    /// Resets to false whenever the automatic queue pipeline (re-)assigns a candidate.
    /// </summary>
    public bool VolumeUserChosen { get; set; }

    public double VisualSimilarity => MatchedCandidate?.VisualSimilarity ?? 0.0;
    public double MatchConfidence => MatchedCandidate?.MatchConfidence ?? 0.0;
}

public class BulkScrapeOptions
{
    public ScrapeMergeMode MergeMode { get; set; } = ScrapeMergeMode.FillMissingOnly;
    public double ConfidenceThreshold { get; set; } = 0.70;
    public double VisualSimilarityThreshold { get; set; } = 0.85;
    public bool EnableSmartSeriesGrouping { get; set; } = true;
    public bool AutoFetchFullMetadataOnMatch { get; set; } = true;
    public bool EnableIntroPageFallback { get; set; } = true;
    public bool StripDetectedIntroPages { get; set; } = false;

    /// <summary>
    /// If true, releases raw extracted cover byte arrays (LocalCoverBytes and TrueCoverBytes)
    /// after perceptual hash computation and candidate evaluation to reduce heap memory pressure.
    /// Default is true.
    /// </summary>
    public bool DiscardCoverBytesAfterHash { get; set; } = true;
}

public class BulkScrapeProgressReport
{
    public int TotalItems { get; set; }
    public int ProcessedItems { get; set; }
    public int MatchedItems { get; set; }
    public int LowConfidenceItems { get; set; }
    public int UnmatchedItems { get; set; }
    public int FailedItems { get; set; }
    public BulkScrapeQueueItem? CurrentItem { get; set; }
    public string StatusMessage { get; set; } = string.Empty;
    public double PercentComplete => TotalItems > 0 ? (double)ProcessedItems / TotalItems * 100.0 : 0;
}

public class BulkScrapeSummaryReport
{
    public int Total { get; set; }
    public int Matched { get; set; }
    public int LowConfidence { get; set; }
    public int Unmatched { get; set; }
    public int Failed { get; set; }
    public int Saved { get; set; }
    public List<BulkScrapeQueueItem> Items { get; set; } = new();
}

public class BulkScrapeQueueService
{
    private readonly MetadataScraperService _scraperService;
    private readonly MetadataEditor _metadataEditor;
    private readonly AppSettingsService _settingsService;
    private readonly HttpClient _thumbnailHttpClient;

    public BulkScrapeQueueService(
        MetadataScraperService? scraperService = null,
        MetadataEditor? metadataEditor = null,
        AppSettingsService? settingsService = null,
        HttpClient? httpClient = null)
    {
        _settingsService = settingsService ?? new AppSettingsService();
        _scraperService = scraperService ?? new MetadataScraperService(_settingsService);
        _metadataEditor = metadataEditor ?? new MetadataEditor();

        // Use the process-wide pooled client unless a caller supplies its own (e.g. a test
        // double). Per-thumbnail time limits are enforced in PopulateCoverHashesForCandidatesAsync
        // with a linked CancellationTokenSource, so the shared instance is never mutated here.
        _thumbnailHttpClient = httpClient ?? SharedHttpClient.Instance;
    }

    /// <summary>
    /// Builds a queue of items from a list of file paths or an entire directory.
    /// </summary>
    public List<BulkScrapeQueueItem> CreateQueue(IEnumerable<string> filePaths)
    {
        var items = new List<BulkScrapeQueueItem>();
        foreach (var path in filePaths)
        {
            if (!File.Exists(path)) continue;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".cbz" && ext != ".cbr") continue;

            ComicInfo existingInfo;
            try
            {
                existingInfo = _metadataEditor.ReadMetadata(path);
            }
            catch
            {
                existingInfo = new ComicInfo();
            }

            var query = MetadataScraperService.ExtractQueryFromComicInfo(existingInfo, path);

            items.Add(new BulkScrapeQueueItem
            {
                FilePath = path,
                ExistingComic = existingInfo,
                ParsedQuery = query,
                Status = BulkScrapeItemStatus.Ready,
                StatusMessage = "Ready"
            });
        }
        return items;
    }

    /// <summary>
    /// Processes all items in the queue using pipelined parallel cover extraction and real-time visual cover matching.
    /// Covers are extracted across parallel background workers, feeding matched candidates into the ComicVine resolution engine concurrently.
    /// </summary>
    public async Task<BulkScrapeSummaryReport> ProcessQueueAsync(
        IList<BulkScrapeQueueItem> queue,
        BulkScrapeOptions? options = null,
        IProgress<BulkScrapeProgressReport>? progress = null,
        CancellationToken ct = default)
    {
        options ??= new BulkScrapeOptions
        {
            MergeMode = _settingsService.Settings.DefaultMergeMode,
            ConfidenceThreshold = _settingsService.Settings.AutoMatchConfidenceThreshold
        };

        var report = new BulkScrapeSummaryReport
        {
            Total = queue.Count,
            Items = queue.ToList()
        };

        if (queue.Count == 0)
        {
            return report;
        }

        int processedCount = 0;
        var volumeCache = new ConcurrentDictionary<string, Task<List<ComicSearchResult>>>(StringComparer.OrdinalIgnoreCase);
        var channel = Channel.CreateBounded<BulkScrapeQueueItem>(new BoundedChannelOptions(Math.Max(16, queue.Count))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false
        });

        // 1. Producer: Parallel Cover Extractor (4-6 workers)
        int extractionConcurrency = Math.Clamp(Environment.ProcessorCount, 2, 6);
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = extractionConcurrency,
            CancellationToken = ct
        };

        var producerTask = Task.Run(async () =>
        {
            try
            {
                await Parallel.ForEachAsync(queue, parallelOptions, async (item, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    item.Status = BulkScrapeItemStatus.ExtractingCover;
                    item.StatusMessage = "Extracting cover...";
                    ReportProgress(progress, queue, processedCount, item, $"Extracting cover for {item.Filename}...");

                    try
                    {
                        item.LocalCoverBytes = _metadataEditor.ExtractCoverImageBytes(item.FilePath);
                        if (item.LocalCoverBytes != null && item.LocalCoverBytes.Length > 0)
                        {
                            item.LocalCoverHash = PerceptualHashService.ComputeDHash(item.LocalCoverBytes);
                            item.LocalThumbnailBytes = PerceptualHashService.CreateThumbnail(item.LocalCoverBytes);
                        }
                    }
                    catch (Exception ex)
                    {
                        item.ErrorMessage = $"Cover extraction error: {ex.Message}";
                        AppLogger.LogWarning($"Bulk scrape cover extraction failed for '{item.FilePath}': {ex.Message}");
                    }

                    await channel.Writer.WriteAsync(item, token);
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AppLogger.LogWarning($"Producer extraction error: {ex.Message}");
            }
            finally
            {
                channel.Writer.Complete();
            }
        }, ct);

        // 2. Consumer: Concurrent Matcher (processes items as soon as their covers are extracted)
        var consumerTask = Task.Run(async () =>
        {
            await foreach (var item in channel.Reader.ReadAllAsync(ct))
            {
                ct.ThrowIfCancellationRequested();
                item.Status = BulkScrapeItemStatus.SearchingComicVine;
                item.StatusMessage = $"Matching '{item.ParsedQuery.Series} #{item.ParsedQuery.IssueNumber}'...";
                ReportProgress(progress, queue, processedCount, item, item.StatusMessage);

                try
                {
                    bool matchedViaVolume = false;

                    // Try smart series volume clustering if enabled
                    if (options.EnableSmartSeriesGrouping && _scraperService.SupportsSeriesSearch && !string.IsNullOrWhiteSpace(item.ParsedQuery.Series))
                    {
                        string seriesName = item.ParsedQuery.Series.Trim();
                        int? seriesYear = item.ParsedQuery.Year;
                        string volumeCacheKey = $"{seriesName}|{seriesYear?.ToString() ?? ""}";
                        var volumeIssuesTask = volumeCache.GetOrAdd(volumeCacheKey, _ => FetchVolumeIssuesForSeriesAsync(seriesName, seriesYear, ct));
                        var volumeIssues = await volumeIssuesTask;

                        if (volumeIssues.Count > 0)
                        {
                            var candidatePool = volumeIssues.Select(CloneSearchResult).ToList();
                            if (!string.IsNullOrWhiteSpace(item.ParsedQuery.IssueNumber))
                            {
                                string cleanTargetNum = ComicVineProvider.NormalizeIssueNumber(item.ParsedQuery.IssueNumber);
                                if (!candidatePool.Any(i => ComicVineProvider.NormalizeIssueNumber(i.IssueNumber) == cleanTargetNum))
                                {
                                    try
                                    {
                                        string volumeId = volumeIssues.First().VolumeId;
                                        var specific = (await _scraperService.FetchSeriesIssuesAsync(volumeId, 1, 10, item.ParsedQuery, ct)).ToList();
                                        await PopulateCoverHashesForCandidatesAsync(specific, ct);
                                        candidatePool.AddRange(specific);
                                    }
                                    catch (OperationCanceledException)
                                    {
                                        throw;
                                    }
                                    catch
                                    {
                                        // Fallback to standard volume issues
                                    }
                                }
                            }

                            item.Status = BulkScrapeItemStatus.ComparingVisuals;
                            item.StatusMessage = "Comparing cover with series volume...";

                            // On-demand cover hashing: Ensure candidates matching this specific issue have cover hashes computed
                            if (item.LocalCoverHash != 0 && !string.IsNullOrWhiteSpace(item.ParsedQuery.IssueNumber))
                            {
                                string cleanTargetNum = ComicVineProvider.NormalizeIssueNumber(item.ParsedQuery.IssueNumber);
                                var unhashedMatches = candidatePool
                                    .Where(c => ComicVineProvider.NormalizeIssueNumber(c.IssueNumber) == cleanTargetNum && (!c.CoverHash.HasValue || c.CoverHash.Value == 0))
                                    .Take(5)
                                    .ToList();

                                if (unhashedMatches.Count > 0)
                                {
                                    await PopulateCoverHashesForCandidatesAsync(unhashedMatches, ct);
                                }
                            }

                            var ranked = RankCandidatesAgainstLocalItem(item, candidatePool, options);
                            if (ranked.Count > 0)
                            {
                                var top = ranked[0];

                                if (options.EnableIntroPageFallback && (top.VisualSimilarity < options.VisualSimilarityThreshold || top.MatchConfidence < options.ConfidenceThreshold))
                                {
                                    var page1Bytes = _metadataEditor.ExtractCoverImageBytes(item.FilePath, pageIndex: 1);
                                    if (page1Bytes != null && page1Bytes.Length > 0)
                                    {
                                        ulong page1Hash = PerceptualHashService.ComputeDHash(page1Bytes);
                                        if (page1Hash != 0)
                                        {
                                            var p1Ranked = RankCandidatesWithHash(item, candidatePool, page1Hash, options);
                                            if (p1Ranked.Count > 0)
                                            {
                                                var topP1 = p1Ranked[0];
                                                double p0Sim = top.VisualSimilarity ?? 0.0;
                                                if (topP1.VisualSimilarity >= options.VisualSimilarityThreshold || (topP1.VisualSimilarity >= 0.70 && topP1.VisualSimilarity > p0Sim + 0.30))
                                                {
                                                    item.DetectedIntroPage = true;
                                                    item.TrueCoverPageIndex = 1;
                                                    item.TrueCoverBytes = page1Bytes;
                                                    item.LocalCoverBytes = page1Bytes;
                                                    item.LocalThumbnailBytes = PerceptualHashService.CreateThumbnail(page1Bytes);
                                                    item.LocalCoverHash = page1Hash;
                                                    ranked = p1Ranked;
                                                    top = topP1;
                                                }
                                            }
                                        }
                                    }
                                }

                                item.Candidates = ranked;
                                item.MatchedCandidate = top;
                                item.VolumeUserChosen = false;

                                string introLabel = item.DetectedIntroPage ? " (Page 2 Cover)" : "";
                                if (top.VisualSimilarity >= options.VisualSimilarityThreshold || top.MatchConfidence >= options.ConfidenceThreshold)
                                {
                                    item.Status = BulkScrapeItemStatus.Matched;
                                    item.StatusMessage = $"Matched{introLabel}: {top.SeriesTitle} #{top.IssueNumber} (Visual: {(int)Math.Round((top.VisualSimilarity ?? 0) * 100)}%)";
                                    item.IsSelected = true;
                                    matchedViaVolume = true;
                                }
                                else
                                {
                                    item.Status = BulkScrapeItemStatus.LowConfidence;
                                    item.StatusMessage = $"Review needed{introLabel} (Confidence: {(int)Math.Round(top.MatchConfidence * 100)}%, Visual: {(int)Math.Round((top.VisualSimilarity ?? 0) * 100)}%)";
                                    item.IsSelected = false; // Auto-uncheck review needed items
                                }
                            }
                        }
                    }

                    // Fallback to individual candidate search if volume matching did not yield a strong match
                    if (!matchedViaVolume)
                    {
                        var candidates = (await _scraperService.SearchCandidatesAsync(item.ParsedQuery, ct)).ToList();
                        if (candidates.Count == 0)
                        {
                            item.Status = BulkScrapeItemStatus.Unmatched;
                            item.StatusMessage = "No results found";
                            item.IsSelected = false;
                        }
                        else
                        {
                            if (item.LocalCoverHash != 0)
                            {
                                await PopulateCoverHashesForCandidatesAsync(candidates.Take(10), ct);
                            }

                            var ranked = RankCandidatesAgainstLocalItem(item, candidates, options);
                            if (ranked.Count > 0)
                            {
                                var top = ranked[0];

                                if (options.EnableIntroPageFallback && (top.VisualSimilarity < options.VisualSimilarityThreshold || top.MatchConfidence < options.ConfidenceThreshold))
                                {
                                    var page1Bytes = _metadataEditor.ExtractCoverImageBytes(item.FilePath, pageIndex: 1);
                                    if (page1Bytes != null && page1Bytes.Length > 0)
                                    {
                                        ulong page1Hash = PerceptualHashService.ComputeDHash(page1Bytes);
                                        if (page1Hash != 0)
                                        {
                                            var p1Ranked = RankCandidatesWithHash(item, candidates, page1Hash, options);
                                            if (p1Ranked.Count > 0)
                                            {
                                                var topP1 = p1Ranked[0];
                                                double p0Sim = top.VisualSimilarity ?? 0.0;
                                                if (topP1.VisualSimilarity >= options.VisualSimilarityThreshold || (topP1.VisualSimilarity >= 0.70 && topP1.VisualSimilarity > p0Sim + 0.30))
                                                {
                                                    item.DetectedIntroPage = true;
                                                    item.TrueCoverPageIndex = 1;
                                                    item.TrueCoverBytes = page1Bytes;
                                                    item.LocalCoverBytes = page1Bytes;
                                                    item.LocalThumbnailBytes = PerceptualHashService.CreateThumbnail(page1Bytes);
                                                    item.LocalCoverHash = page1Hash;
                                                    ranked = p1Ranked;
                                                    top = topP1;
                                                }
                                            }
                                        }
                                    }
                                }

                                item.Candidates = ranked;
                                item.MatchedCandidate = top;
                                item.VolumeUserChosen = false;

                                string introLabel = item.DetectedIntroPage ? " (Page 2 Cover)" : "";
                                if (top.VisualSimilarity >= options.VisualSimilarityThreshold || top.MatchConfidence >= options.ConfidenceThreshold)
                                {
                                    item.Status = BulkScrapeItemStatus.Matched;
                                    item.StatusMessage = $"Matched{introLabel}: {top.SeriesTitle} #{top.IssueNumber} (Visual: {(int)Math.Round((top.VisualSimilarity ?? 0) * 100)}%)";
                                    item.IsSelected = true;
                                }
                                else
                                {
                                    item.Status = BulkScrapeItemStatus.LowConfidence;
                                    item.StatusMessage = $"Review needed{introLabel} (Confidence: {(int)Math.Round(top.MatchConfidence * 100)}%, Visual: {(int)Math.Round((top.VisualSimilarity ?? 0) * 100)}%)";
                                    item.IsSelected = false; // Auto-uncheck review needed items
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    item.Status = BulkScrapeItemStatus.Error;
                    item.StatusMessage = $"Error: {ex.Message}";
                    item.ErrorMessage = ex.ToString();
                    item.IsSelected = false;
                    AppLogger.LogWarning($"Bulk scrape item error for '{item.FilePath}': {ex.Message}");
                }

                Interlocked.Increment(ref processedCount);
                ReportProgress(progress, queue, processedCount, item, item.StatusMessage);

                if (options.DiscardCoverBytesAfterHash)
                {
                    item.LocalCoverBytes = null;
                    item.TrueCoverBytes = null;
                }
            }
        }, ct);

        await Task.WhenAll(producerTask, consumerTask);

        // Flush scraper cache to disk
        _scraperService.FlushCache();

        // Populate summary metrics
        report.Matched = queue.Count(x => x.Status == BulkScrapeItemStatus.Matched);
        report.LowConfidence = queue.Count(x => x.Status == BulkScrapeItemStatus.LowConfidence);
        report.Unmatched = queue.Count(x => x.Status == BulkScrapeItemStatus.Unmatched);
        report.Failed = queue.Count(x => x.Status == BulkScrapeItemStatus.Error);

        ReportProgress(progress, queue, queue.Count, null, $"Bulk scrape complete. {report.Matched} matched, {report.LowConfidence} need review.");
        return report;
    }

    private async Task<List<ComicSearchResult>> FetchVolumeIssuesForSeriesAsync(string seriesName, int? sampleYear, CancellationToken ct)
    {
        try
        {
            var seriesResults = (await _scraperService.SearchSeriesAsync(seriesName, ct)).ToList();
            SeriesSearchResult? matchingVolume = null;

            if (sampleYear.HasValue)
            {
                matchingVolume = seriesResults
                    .Where(v => v.StartYear.HasValue && v.StartYear.Value <= sampleYear.Value)
                    .OrderByDescending(v => v.StartYear ?? 0)
                    .FirstOrDefault()
                    ?? seriesResults.FirstOrDefault(v => v.StartYear.HasValue && Math.Abs(v.StartYear.Value - sampleYear.Value) <= 1)
                    ?? seriesResults.FirstOrDefault();
            }
            else
            {
                matchingVolume = seriesResults.FirstOrDefault();
            }

            if (matchingVolume != null)
            {
                var volumeIssues = (await _scraperService.FetchSeriesIssuesAsync(matchingVolume.VolumeId, 1, 100, null, ct)).ToList();
                foreach (var vIssue in volumeIssues)
                {
                    vIssue.VolumeStartYear = matchingVolume.StartYear;
                }
                await PopulateCoverHashesForCandidatesAsync(volumeIssues.Take(50), ct);
                return volumeIssues;
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogWarning($"Error fetching volume issues for series '{seriesName}': {ex.Message}");
        }

        return new List<ComicSearchResult>();
    }

    /// <summary>
    /// Re-evaluates and matches all un-saved or unmatched queue items against a user-selected series volume.
    /// </summary>
    public async Task<int> RematchUnmatchedItemsWithSeriesAsync(
        IEnumerable<BulkScrapeQueueItem> queue,
        string volumeId,
        string seriesTitle,
        int? volumeStartYear,
        BulkScrapeOptions options,
        IProgress<BulkScrapeProgressReport>? progress = null,
        CancellationToken ct = default)
    {
        var queueList = queue as IList<BulkScrapeQueueItem> ?? queue.ToList();
        var targetList = queueList
            .Where(i => i.Status != BulkScrapeItemStatus.Saved && (i.Status == BulkScrapeItemStatus.Unmatched || i.Status == BulkScrapeItemStatus.LowConfidence || i.Status == BulkScrapeItemStatus.Error || i.MatchedCandidate == null))
            .ToList();

        return await RematchItemsWithSeriesCoreAsync(targetList, volumeId, seriesTitle, volumeStartYear, options, progress, ct);
    }

    /// <summary>
    /// Re-evaluates and matches an explicit list of user-chosen queue items against a series volume,
    /// regardless of their current status (only already-saved items are skipped).
    /// Used when a series is applied to multiple highlighted rows at once.
    /// </summary>
    public async Task<int> RematchSelectedItemsWithSeriesAsync(
        IEnumerable<BulkScrapeQueueItem> items,
        string volumeId,
        string seriesTitle,
        int? volumeStartYear,
        BulkScrapeOptions options,
        IProgress<BulkScrapeProgressReport>? progress = null,
        CancellationToken ct = default)
    {
        var targetList = items
            .Where(i => i.Status != BulkScrapeItemStatus.Saved)
            .Distinct()
            .ToList();

        return await RematchItemsWithSeriesCoreAsync(targetList, volumeId, seriesTitle, volumeStartYear, options, progress, ct);
    }

    private async Task<int> RematchItemsWithSeriesCoreAsync(
        IList<BulkScrapeQueueItem> targetList,
        string volumeId,
        string seriesTitle,
        int? volumeStartYear,
        BulkScrapeOptions options,
        IProgress<BulkScrapeProgressReport>? progress,
        CancellationToken ct)
    {
        if (targetList.Count == 0) return 0;

        AppLogger.LogInfo($"[BulkScrape] Rematching {targetList.Count} items against chosen series '{seriesTitle}' (Volume {volumeId})...");

        // Fetch initial batch of issues for the volume
        var volumeIssues = (await _scraperService.FetchSeriesIssuesAsync(volumeId, 1, 100, null, ct)).ToList();
        foreach (var vIssue in volumeIssues)
        {
            vIssue.VolumeStartYear = volumeStartYear;
            if (string.IsNullOrWhiteSpace(vIssue.SeriesTitle)) vIssue.SeriesTitle = seriesTitle;
        }

        // Pre-populate hashes for top issues
        await PopulateCoverHashesForCandidatesAsync(volumeIssues.Take(50), ct);

        int matchedCount = 0;
        for (int i = 0; i < targetList.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = targetList[i];

            item.Status = BulkScrapeItemStatus.ComparingVisuals;
            item.StatusMessage = $"Rematching against '{seriesTitle}'...";
            ReportProgress(progress, targetList, i + 1, item, item.StatusMessage);

            try
            {
                // Ensure the item has a local cover hash even when the main queue pipeline
                // (ProcessQueueAsync) never ran for it — otherwise visual confirmation is silently lost.
                if (item.LocalCoverHash == 0)
                {
                    try
                    {
                        var coverBytes = _metadataEditor.ExtractCoverImageBytes(item.FilePath);
                        if (coverBytes != null && coverBytes.Length > 0)
                        {
                            ulong coverHash = PerceptualHashService.ComputeDHash(coverBytes);
                            if (coverHash != 0)
                            {
                                item.LocalCoverHash = coverHash;
                                item.LocalCoverBytes ??= coverBytes;
                                item.LocalThumbnailBytes ??= PerceptualHashService.CreateThumbnail(coverBytes);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLogger.LogWarning($"[BulkScrape] Rematch cover extraction failed for '{item.Filename}': {ex.Message}");
                    }
                }

                // The shared volume issue objects act as a cover-hash cache across queue items.
                // Scoring mutates them, so the ranked results must be cloned per item — otherwise a
                // later item's ranking clobbers MatchConfidence/VisualSimilarity on rows already matched.
                var candidatePool = volumeIssues.ToList();

                // If specific issue number is needed and not present in initial 100, fetch specifically
                if (!string.IsNullOrWhiteSpace(item.ParsedQuery.IssueNumber))
                {
                    string cleanTargetNum = ComicVineProvider.NormalizeIssueNumber(item.ParsedQuery.IssueNumber);
                    if (!candidatePool.Any(iss => ComicVineProvider.NormalizeIssueNumber(iss.IssueNumber) == cleanTargetNum))
                    {
                        try
                        {
                            var specific = (await _scraperService.FetchSeriesIssuesAsync(volumeId, 1, 10, item.ParsedQuery, ct)).ToList();
                            foreach (var s in specific)
                            {
                                s.VolumeStartYear = volumeStartYear;
                                if (string.IsNullOrWhiteSpace(s.SeriesTitle)) s.SeriesTitle = seriesTitle;
                            }
                            await PopulateCoverHashesForCandidatesAsync(specific, ct);
                            candidatePool.AddRange(specific);
                        }
                        catch { }
                    }
                }

                // Ensure candidate covers have hashes for this issue
                if (item.LocalCoverHash != 0 && !string.IsNullOrWhiteSpace(item.ParsedQuery.IssueNumber))
                {
                    string cleanTargetNum = ComicVineProvider.NormalizeIssueNumber(item.ParsedQuery.IssueNumber);
                    var unhashed = candidatePool
                        .Where(c => ComicVineProvider.NormalizeIssueNumber(c.IssueNumber) == cleanTargetNum && (!c.CoverHash.HasValue || c.CoverHash.Value == 0))
                        .Take(5)
                        .ToList();
                    if (unhashed.Count > 0)
                    {
                        await PopulateCoverHashesForCandidatesAsync(unhashed, ct);
                    }
                }

                var ranked = RankCandidatesAgainstLocalItem(item, candidatePool, options)
                    .Select(CloneSearchResult)
                    .ToList();
                if (ranked.Count > 0)
                {
                    var top = ranked[0];

                    if (options.EnableIntroPageFallback && (top.VisualSimilarity < options.VisualSimilarityThreshold || top.MatchConfidence < options.ConfidenceThreshold))
                    {
                        var page1Bytes = _metadataEditor.ExtractCoverImageBytes(item.FilePath, pageIndex: 1);
                        if (page1Bytes != null && page1Bytes.Length > 0)
                        {
                            ulong page1Hash = PerceptualHashService.ComputeDHash(page1Bytes);
                            if (page1Hash != 0)
                            {
                                var p1Ranked = RankCandidatesWithHash(item, candidatePool, page1Hash, options)
                                    .Select(CloneSearchResult)
                                    .ToList();
                                if (p1Ranked.Count > 0)
                                {
                                    var topP1 = p1Ranked[0];
                                    double p0Sim = top.VisualSimilarity ?? 0.0;
                                    if (topP1.VisualSimilarity >= options.VisualSimilarityThreshold || (topP1.VisualSimilarity >= 0.70 && topP1.VisualSimilarity > p0Sim + 0.30))
                                    {
                                        item.DetectedIntroPage = true;
                                        item.TrueCoverPageIndex = 1;
                                        item.TrueCoverBytes = page1Bytes;
                                        item.LocalCoverBytes = page1Bytes;
                                        item.LocalThumbnailBytes = PerceptualHashService.CreateThumbnail(page1Bytes);
                                        item.LocalCoverHash = page1Hash;
                                        ranked = p1Ranked;
                                        top = topP1;
                                    }
                                }
                            }
                        }
                    }

                    item.Candidates = ranked;
                    item.MatchedCandidate = top;
                    // The volume was explicitly chosen by the user via the Series Search Wizard,
                    // so its Publisher/Imprint are trustworthy for these rows.
                    item.VolumeUserChosen = true;

                    if (top.MatchConfidence >= options.ConfidenceThreshold || (top.VisualSimilarity.HasValue && top.VisualSimilarity.Value >= options.VisualSimilarityThreshold))
                    {
                        item.Status = BulkScrapeItemStatus.Matched;
                        string introLabel = item.DetectedIntroPage ? " [Page 2 Cover]" : "";
                        item.StatusMessage = $"Matched: {top.SeriesTitle} #{top.IssueNumber}{introLabel} (Confidence: {(int)Math.Round(top.MatchConfidence * 100)}%)";
                        item.IsSelected = true;
                        matchedCount++;
                    }
                    else
                    {
                        item.Status = BulkScrapeItemStatus.LowConfidence;
                        string introLabel = item.DetectedIntroPage ? " [Page 2 Cover]" : "";
                        item.StatusMessage = $"Review needed{introLabel} (Confidence: {(int)Math.Round(top.MatchConfidence * 100)}%, Visual: {(int)Math.Round((top.VisualSimilarity ?? 0) * 100)}%)";
                        item.IsSelected = false;
                    }
                }
                else
                {
                    item.Status = BulkScrapeItemStatus.Unmatched;
                    item.StatusMessage = $"No issue match found in series '{seriesTitle}'";
                    item.MatchedCandidate = null;
                    item.VolumeUserChosen = false;
                    item.IsSelected = false;
                }
            }
            catch (Exception ex)
            {
                item.Status = BulkScrapeItemStatus.Error;
                item.StatusMessage = $"Error: {ex.Message}";
                item.ErrorMessage = ex.ToString();
                item.IsSelected = false;
            }

            ReportProgress(progress, targetList, i + 1, item, item.StatusMessage);

            if (options.DiscardCoverBytesAfterHash)
            {
                item.LocalCoverBytes = null;
                item.TrueCoverBytes = null;
            }
        }

        return matchedCount;
    }

    /// <summary>
    /// Applies matched metadata to selected comic files and saves back to archives, optionally auto-renaming files and stripping detected intro pages.
    /// </summary>
    public async Task<int> ApplyMatchedMetadataAsync(
        IEnumerable<BulkScrapeQueueItem> items,
        ScrapeMergeMode mergeMode,
        bool renameFiles = false,
        string renameTemplate = ComicFileRenamer.DefaultTemplate,
        bool stripDetectedIntroPages = false,
        IProgress<BulkScrapeProgressReport>? progress = null,
        CancellationToken ct = default,
        string? batchJobId = null)
    {
        var targetList = items.Where(i => i.IsSelected && i.MatchedCandidate != null).ToList();
        int savedCount = 0;
        string batchId = batchJobId ?? ("batch_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6]);

        for (int i = 0; i < targetList.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = targetList[i];
            item.StatusMessage = "Saving metadata to archive...";

            try
            {
                if (stripDetectedIntroPages && item.DetectedIntroPage)
                {
                    try
                    {
                        item.StatusMessage = "Stripping provider intro page...";
                        var stripRes = _metadataEditor.StripFirstPage(item.FilePath);
                        if (stripRes.Success)
                        {
                            item.FilePath = stripRes.FilePath;
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLogger.LogWarning($"Failed to strip intro page from '{item.FilePath}': {ex.Message}");
                    }
                }

                var fetched = item.FetchedMetadata ?? await _scraperService.FetchMetadataAsync(item.MatchedCandidate!.IssueId, ct);
                item.FetchedMetadata = fetched;

                // Provenance gate: Publisher/Imprint are volume attributes and may only be
                // written when the user explicitly chose the volume (wizard pick / series
                // rematch / manually confirmed match). Automatic ranking cannot tell
                // publisher editions with near-identical covers apart — stay neutral then.
                if (!item.VolumeUserChosen)
                {
                    fetched.Publisher = null;
                    fetched.Imprint = null;
                }

                _metadataEditor.EditMetadata(
                    item.FilePath,
                    comic =>
                    {
                        _scraperService.ApplyMetadata(comic, fetched, mergeMode);
                    },
                    batchJobId: batchId,
                    changeReason: $"Bulk Auto-Tag ComicVine ({item.MatchedCandidate?.SeriesTitle} #{item.MatchedCandidate?.IssueNumber})",
                    coverDHash: item.LocalCoverHash != 0 ? item.LocalCoverHash.ToString("X16") : null,
                    matchedThumbnailUrl: !string.IsNullOrEmpty(item.MatchedCandidate?.SmallCoverUrl) ? item.MatchedCandidate.SmallCoverUrl : item.MatchedCandidate?.CoverUrl,
                    matchConfidence: item.MatchedCandidate?.MatchConfidence,
                    visualSimilarity: item.MatchedCandidate?.VisualSimilarity);

                // Update item path if a CBR was converted to CBZ during repackaging
                if (Path.GetExtension(item.FilePath).Equals(".cbr", StringComparison.OrdinalIgnoreCase))
                {
                    string targetCbz = Path.ChangeExtension(item.FilePath, ".cbz");
                    if (File.Exists(targetCbz))
                    {
                        item.FilePath = targetCbz;
                    }
                }

                if (renameFiles)
                {
                    try
                    {
                        var updatedComic = _metadataEditor.ReadMetadata(item.FilePath);
                        string newFilename = ComicFileRenamer.GenerateFilename(updatedComic, item.FilePath, renameTemplate, preserveScanInfo: false);
                        if (!string.Equals(item.Filename, newFilename, StringComparison.Ordinal))
                        {
                            string newPath = ComicFileRenamer.RenameFile(item.FilePath, newFilename, overwrite: false);
                            item.FilePath = newPath;
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLogger.LogWarning($"Auto-rename skipped for '{item.FilePath}': {ex.Message}");
                    }
                }

                item.Status = BulkScrapeItemStatus.Saved;
                item.StatusMessage = "Saved successfully";
                savedCount++;
            }
            catch (Exception ex)
            {
                item.Status = BulkScrapeItemStatus.Error;
                item.StatusMessage = $"Save failed: {ex.Message}";
                item.ErrorMessage = ex.ToString();
            }

            if (progress != null)
            {
                progress.Report(new BulkScrapeProgressReport
                {
                    TotalItems = targetList.Count,
                    ProcessedItems = i + 1,
                    MatchedItems = savedCount,
                    CurrentItem = item,
                    StatusMessage = $"Saved {i + 1}/{targetList.Count}: {item.Filename}"
                });
            }
        }

        return savedCount;
    }

    private async Task PopulateCoverHashesForCandidatesAsync(IEnumerable<ComicSearchResult> candidates, CancellationToken ct)
    {
        using var throttle = new SemaphoreSlim(4, 4);
        var tasks = candidates.Select(async candidate =>
        {
            if (candidate.CoverHash.HasValue && candidate.CoverHash.Value != 0) return;

            string url = !string.IsNullOrEmpty(candidate.SmallCoverUrl) ? candidate.SmallCoverUrl : candidate.CoverUrl;
            if (string.IsNullOrEmpty(url)) return;

            await throttle.WaitAsync(ct);
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

                byte[] bytes = await _thumbnailHttpClient.GetByteArrayAsync(url, timeoutCts.Token);
                candidate.CoverHash = PerceptualHashService.ComputeDHash(bytes);
            }
            catch
            {
                // Ignore individual thumbnail fetch errors or timeouts
            }
            finally
            {
                throttle.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    private static List<ComicSearchResult> RankCandidatesAgainstLocalItem(
        BulkScrapeQueueItem item,
        IEnumerable<ComicSearchResult> candidates,
        BulkScrapeOptions options)
    {
        return RankCandidatesWithHash(item, candidates, item.LocalCoverHash, options);
    }

    private static List<ComicSearchResult> RankCandidatesWithHash(
        BulkScrapeQueueItem item,
        IEnumerable<ComicSearchResult> candidates,
        ulong coverHash,
        BulkScrapeOptions options)
    {
        var list = candidates.ToList();

        foreach (var cand in list)
        {
            if (coverHash != 0 && cand.CoverHash.HasValue && cand.CoverHash.Value != 0)
            {
                cand.VisualSimilarity = PerceptualHashService.CalculateSimilarity(coverHash, cand.CoverHash.Value);
            }
            cand.MatchConfidence = ComicVineProvider.CalculateConfidence(cand, item.ParsedQuery, coverHash != 0 ? coverHash : null);
        }

        // Rank primarily by combined MatchConfidence, then by visual similarity
        return list
            .OrderByDescending(c => c.MatchConfidence)
            .ThenByDescending(c => c.VisualSimilarity ?? 0.0)
            .ToList();
    }

    private static void ReportProgress(
        IProgress<BulkScrapeProgressReport>? progress,
        IList<BulkScrapeQueueItem> queue,
        int processedCount,
        BulkScrapeQueueItem? currentItem,
        string message)
    {
        if (progress == null) return;

        progress.Report(new BulkScrapeProgressReport
        {
            TotalItems = queue.Count,
            ProcessedItems = processedCount,
            MatchedItems = queue.Count(x => x.Status == BulkScrapeItemStatus.Matched || x.Status == BulkScrapeItemStatus.Saved),
            LowConfidenceItems = queue.Count(x => x.Status == BulkScrapeItemStatus.LowConfidence),
            UnmatchedItems = queue.Count(x => x.Status == BulkScrapeItemStatus.Unmatched),
            FailedItems = queue.Count(x => x.Status == BulkScrapeItemStatus.Error),
            CurrentItem = currentItem,
            StatusMessage = message
        });
    }

    private static ComicSearchResult CloneSearchResult(ComicSearchResult src) => new()
    {
        IssueId = src.IssueId,
        VolumeId = src.VolumeId,
        SeriesTitle = src.SeriesTitle,
        IssueNumber = src.IssueNumber,
        IssueTitle = src.IssueTitle,
        Publisher = src.Publisher,
        CoverDate = src.CoverDate,
        CoverUrl = src.CoverUrl,
        SmallCoverUrl = src.SmallCoverUrl,
        SiteDetailUrl = src.SiteDetailUrl,
        Description = src.Description,
        MatchConfidence = src.MatchConfidence,
        VolumeStartYear = src.VolumeStartYear,
        CoverHash = src.CoverHash,
        VisualSimilarity = src.VisualSimilarity
    };
}
