using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using InkTag.Core;
using InkTag.Core.Configuration;
using InkTag.Core.Images;
using InkTag.Core.Scrapers;
using SharpCompress.Common;
using SharpCompress.Writers;
using SharpCompress.Writers.Zip;
using SkiaSharp;
using Xunit;

namespace InkTag.Tests;

[Collection("ProcessStateTests")]
public class BulkScrapeTests
{
    private class MockScraperProvider : IMetadataScraperProvider
    {
        public string ProviderName => "MockProvider";
        public bool RequiresApiKey => false;
        public bool SupportsSeriesSearch => true;

        public int SearchSeriesCalls { get; private set; }
        public int FetchSeriesIssuesCalls { get; private set; }
        public int SearchAsyncCalls { get; private set; }
        public int FetchComicMetadataCalls { get; private set; }

        public List<SeriesSearchResult> SeriesResults { get; set; } = new();
        public List<ComicSearchResult> VolumeIssues { get; set; } = new();
        public List<ComicSearchResult> SearchResults { get; set; } = new();
        public ComicInfo FetchedMetadata { get; set; } = new() { Title = "Mock Fetched Title", Writer = "Mock Writer" };

        public Task<IEnumerable<ComicSearchResult>> SearchAsync(ComicSearchQuery query, string apiKey, CancellationToken ct = default)
        {
            SearchAsyncCalls++;
            return Task.FromResult<IEnumerable<ComicSearchResult>>(SearchResults);
        }

        public Task<ComicInfo> FetchComicMetadataAsync(string issueId, string apiKey, CancellationToken ct = default)
        {
            FetchComicMetadataCalls++;
            return Task.FromResult(FetchedMetadata);
        }

        public Task<IEnumerable<SeriesSearchResult>> SearchSeriesAsync(string seriesTitle, string apiKey, CancellationToken ct = default)
        {
            SearchSeriesCalls++;
            return Task.FromResult<IEnumerable<SeriesSearchResult>>(SeriesResults);
        }

        public Task<IEnumerable<ComicSearchResult>> FetchSeriesIssuesAsync(string volumeId, string apiKey, int page = 1, int pageSize = 50, ComicSearchQuery? query = null, CancellationToken ct = default)
        {
            FetchSeriesIssuesCalls++;
            return Task.FromResult<IEnumerable<ComicSearchResult>>(VolumeIssues);
        }
    }

    private string CreateTestCbzWithCover(string filename, string? title = null, string? series = null, string? number = null)
    {
        string cbzPath = Path.Combine(Path.GetTempPath(), filename);
        string imgPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");

        try
        {
            // Create a small valid test JPEG image with non-uniform pixels so dHash is non-zero
            using (var bitmap = new SKBitmap(64, 96))
            {
                using (var canvas = new SKCanvas(bitmap))
                {
                    canvas.Clear(SKColors.White);
                    using var paint = new SKPaint { Color = SKColors.Black };
                    canvas.DrawRect(32, 0, 32, 96, paint);
                }

                using (var image = SKImage.FromBitmap(bitmap))
                using (var data = image.Encode(SKEncodedImageFormat.Jpeg, 90))
                {
                    File.WriteAllBytes(imgPath, data.ToArray());
                }
            }

            using (var fs = File.OpenWrite(cbzPath))
            using (var writer = new ZipWriter(fs, new ZipWriterOptions(CompressionType.Deflate)))
            {
                writer.Write("001_cover.jpg", imgPath);

                if (title != null || series != null || number != null)
                {
                    var comicInfo = new ComicInfo { Title = title, Series = series, Number = number };
                    string xmlPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xml");
                    using (var xmlFs = File.OpenWrite(xmlPath))
                    {
                        new System.Xml.Serialization.XmlSerializer(typeof(ComicInfo)).Serialize(xmlFs, comicInfo);
                    }
                    writer.Write("ComicInfo.xml", xmlPath);
                    File.Delete(xmlPath);
                }
            }

            return cbzPath;
        }
        finally
        {
            if (File.Exists(imgPath)) File.Delete(imgPath);
        }
    }

    [Fact]
    public void CreateQueue_ExtractsComicInfoAndParsesQueryCorrectly()
    {
        string cbz1 = CreateTestCbzWithCover("Saga #01 (2012).cbz");
        string cbz2 = CreateTestCbzWithCover("Paper Girls 002.cbz", series: "Paper Girls", number: "2");

        try
        {
            var service = new BulkScrapeQueueService();
            var queue = service.CreateQueue(new[] { cbz1, cbz2 });

            Assert.Equal(2, queue.Count);

            Assert.Equal("Saga", queue[0].ParsedQuery.Series);
            Assert.Equal("1", queue[0].ParsedQuery.IssueNumber);
            Assert.Equal(2012, queue[0].ParsedQuery.Year);
            Assert.Equal(BulkScrapeItemStatus.Ready, queue[0].Status);

            Assert.Equal("Paper Girls", queue[1].ParsedQuery.Series);
            Assert.Equal("2", queue[1].ParsedQuery.IssueNumber);
        }
        finally
        {
            if (File.Exists(cbz1)) File.Delete(cbz1);
            if (File.Exists(cbz2)) File.Delete(cbz2);
        }
    }

    [Fact]
    public async Task ProcessQueueAsync_WithSmartSeriesGrouping_FetchesVolumeOnceAndMatchesCovers()
    {
        string cbz1 = CreateTestCbzWithCover("Saga #01 (2012).cbz");
        string cbz2 = CreateTestCbzWithCover("Saga #02 (2012).cbz");

        try
        {
            var mockProvider = new MockScraperProvider
            {
                SeriesResults = new List<SeriesSearchResult>
                {
                    new SeriesSearchResult { VolumeId = "4050-48229", SeriesTitle = "Saga", StartYear = 2012 }
                },
                VolumeIssues = new List<ComicSearchResult>
                {
                    new ComicSearchResult { IssueId = "4000-101", SeriesTitle = "Saga", IssueNumber = "01", IssueTitle = "Chapter 1" },
                    new ComicSearchResult { IssueId = "4000-102", SeriesTitle = "Saga", IssueNumber = "02", IssueTitle = "Chapter 2" }
                }
            };

            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            // Disposed explicitly: MetadataScraperService carries a debounced background cache
            // flush timer; disposing synchronously prevents cross-test async bleed into
            // process-global state (AppLogger/settings tests in the same assembly).
            using var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var queueService = new BulkScrapeQueueService(scraperService, null, settingsService);

            var queue = queueService.CreateQueue(new[] { cbz1, cbz2 });
            var options = new BulkScrapeOptions
            {
                EnableSmartSeriesGrouping = true,
                ConfidenceThreshold = 0.50
            };

            var report = await queueService.ProcessQueueAsync(queue, options);

            // Series volume should be queried once, not per-item
            Assert.Equal(1, mockProvider.SearchSeriesCalls);
            Assert.Equal(1, mockProvider.FetchSeriesIssuesCalls);
            Assert.Equal(0, mockProvider.SearchAsyncCalls); // Avoided standalone search!

            Assert.Equal(2, report.Total);
            Assert.Equal(2, report.Matched);
            Assert.Equal(BulkScrapeItemStatus.Matched, queue[0].Status);
            Assert.Equal("Chapter 1", queue[0].MatchedCandidate?.IssueTitle);
            Assert.Equal("Chapter 2", queue[1].MatchedCandidate?.IssueTitle);
        }
        finally
        {
            if (File.Exists(cbz1)) File.Delete(cbz1);
            if (File.Exists(cbz2)) File.Delete(cbz2);
        }
    }

    [Fact]
    public async Task ProcessQueueAsync_WithMixedFolder_FallsBackToIndividualSearch()
    {
        string cbz1 = CreateTestCbzWithCover("Batman 001.cbz");
        string cbz2 = CreateTestCbzWithCover("Spider-Man 001.cbz");

        try
        {
            var mockProvider = new MockScraperProvider
            {
                SearchResults = new List<ComicSearchResult>
                {
                    new ComicSearchResult { IssueId = "4000-999", SeriesTitle = "Batman", IssueNumber = "001", MatchConfidence = 0.95 }
                }
            };

            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            // Disposed explicitly: MetadataScraperService carries a debounced background cache
            // flush timer; disposing synchronously prevents cross-test async bleed into
            // process-global state (AppLogger/settings tests in the same assembly).
            using var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var queueService = new BulkScrapeQueueService(scraperService, null, settingsService);

            var queue = queueService.CreateQueue(new[] { cbz1, cbz2 });
            var options = new BulkScrapeOptions
            {
                EnableSmartSeriesGrouping = true,
                ConfidenceThreshold = 0.70
            };

            var report = await queueService.ProcessQueueAsync(queue, options);

            // Each unique series triggers individual search
            Assert.True(mockProvider.SearchAsyncCalls >= 1);
            Assert.Equal(2, report.Total);
        }
        finally
        {
            if (File.Exists(cbz1)) File.Delete(cbz1);
            if (File.Exists(cbz2)) File.Delete(cbz2);
        }
    }

    [Fact]
    public async Task ProcessQueueAsync_HonorsCancellationToken()
    {
        string cbz1 = CreateTestCbzWithCover("Saga #01.cbz");
        string cbz2 = CreateTestCbzWithCover("Saga #02.cbz");

        try
        {
            var queueService = new BulkScrapeQueueService();
            var queue = queueService.CreateQueue(new[] { cbz1, cbz2 });

            using var cts = new CancellationTokenSource();
            cts.Cancel(); // Cancel immediately

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                queueService.ProcessQueueAsync(queue, null, null, cts.Token));
        }
        finally
        {
            if (File.Exists(cbz1)) File.Delete(cbz1);
            if (File.Exists(cbz2)) File.Delete(cbz2);
        }
    }

    [Fact]
    public async Task ApplyMatchedMetadataAsync_WritesMetadataToCbzArchive()
    {
        string cbz = CreateTestCbzWithCover("Saga #01.cbz", title: "Original Title");

        try
        {
            var mockProvider = new MockScraperProvider
            {
                FetchedMetadata = new ComicInfo
                {
                    Title = "Chapter One",
                    Series = "Saga",
                    Number = "1",
                    Writer = "Brian K. Vaughan",
                    Penciller = "Fiona Staples",
                    Year = 2012
                }
            };

            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            // Disposed explicitly: MetadataScraperService carries a debounced background cache
            // flush timer; disposing synchronously prevents cross-test async bleed into
            // process-global state (AppLogger/settings tests in the same assembly).
            using var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var editor = new MetadataEditor();
            var queueService = new BulkScrapeQueueService(scraperService, editor, settingsService);

            var queue = queueService.CreateQueue(new[] { cbz });
            queue[0].MatchedCandidate = new ComicSearchResult { IssueId = "4000-101", SeriesTitle = "Saga", IssueNumber = "1" };
            queue[0].IsSelected = true;

            int saved = await queueService.ApplyMatchedMetadataAsync(queue, ScrapeMergeMode.OverwriteAll);
            Assert.Equal(1, saved);
            Assert.Equal(BulkScrapeItemStatus.Saved, queue[0].Status);

            // Verify disk archive was updated
            var updated = editor.ReadMetadata(cbz);
            Assert.Equal("Chapter One", updated.Title);
            Assert.Equal("Brian K. Vaughan", updated.Writer);
            Assert.Equal("Fiona Staples", updated.Penciller);
            Assert.Equal(2012, updated.Year);
        }
        finally
        {
            if (File.Exists(cbz)) File.Delete(cbz);
        }
    }

    [Fact]
    public async Task ApplyMatchedMetadataAsync_WithRenameFiles_RenamesArchiveOnDisk()
    {
        string cbz = CreateTestCbzWithCover("old_ugly_saga_scan.cbz", title: "Chapter One");
        string? renamedPath = null;

        try
        {
            var mockProvider = new MockScraperProvider
            {
                FetchedMetadata = new ComicInfo
                {
                    Title = "Chapter One",
                    Series = "Saga",
                    Number = "1",
                    Writer = "Brian K. Vaughan",
                    Year = 2012
                }
            };

            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            // Disposed explicitly: MetadataScraperService carries a debounced background cache
            // flush timer; disposing synchronously prevents cross-test async bleed into
            // process-global state (AppLogger/settings tests in the same assembly).
            using var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var editor = new MetadataEditor();
            var queueService = new BulkScrapeQueueService(scraperService, editor, settingsService);

            var queue = queueService.CreateQueue(new[] { cbz });
            queue[0].MatchedCandidate = new ComicSearchResult { IssueId = "4000-101", SeriesTitle = "Saga", IssueNumber = "1" };
            queue[0].IsSelected = true;

            int saved = await queueService.ApplyMatchedMetadataAsync(
                queue,
                ScrapeMergeMode.OverwriteAll,
                renameFiles: true,
                renameTemplate: "{Series} #{Number:3} ({Year})");

            Assert.Equal(1, saved);
            Assert.Equal(BulkScrapeItemStatus.Saved, queue[0].Status);

            renamedPath = queue[0].FilePath;
            Assert.False(File.Exists(cbz));
            Assert.True(File.Exists(renamedPath));
            Assert.Equal("Saga #001 (2012).cbz", Path.GetFileName(renamedPath));
        }
        finally
        {
            if (File.Exists(cbz)) File.Delete(cbz);
            if (renamedPath != null && File.Exists(renamedPath)) File.Delete(renamedPath);
        }
    }

    [Fact]
    public void CreateQueue_InfersSeriesAndYearFromParentFolder_ForSparseFilenames()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "InkTagTest_" + Guid.NewGuid().ToString("N"));
        string seriesDir = Path.Combine(tempDir, "The Avengers (1963)");
        Directory.CreateDirectory(seriesDir);
        string cbz = Path.Combine(seriesDir, "048.cbz");

        using (var zip = System.IO.Compression.ZipFile.Open(cbz, System.IO.Compression.ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("page_001.jpg");
            using var stream = entry.Open();
            stream.Write(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 });
        }

        try
        {
            var queueService = new BulkScrapeQueueService();
            var queue = queueService.CreateQueue(new[] { cbz });

            Assert.Single(queue);
            Assert.Equal("The Avengers", queue[0].ParsedQuery.Series);
            Assert.Equal("48", queue[0].ParsedQuery.IssueNumber);
            Assert.Equal(1963, queue[0].ParsedQuery.Year);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public void BulkScrapeItemViewModel_GeneratesInformativeTooltipsAndBadges()
    {
        var item = new BulkScrapeQueueItem
        {
            FilePath = "C:\\Comics\\The Avengers #063 (1969).cbz",
            ParsedQuery = new ComicSearchQuery
            {
                Series = "The Avengers",
                IssueNumber = "63",
                Year = 1969
            },
            LocalCoverBytes = new byte[] { 1, 2, 3 },
            LocalCoverHash = 0xAAAAAAAAAAAAAAAAUL
        };

        var candidate = new ComicSearchResult
        {
            SeriesTitle = "The Avengers",
            IssueNumber = "63",
            VolumeStartYear = 1963,
            VisualSimilarity = 0.94,
            MatchConfidence = 0.95
        };

        var vm = new InkTag.Gui.ViewModels.BulkScrapeItemViewModel(item);
        vm.MatchedCandidate = candidate;

        Assert.Equal("94%", vm.VisualMatchLabel);
        Assert.Contains("94%", vm.VisualMatchTooltip);
        Assert.Contains("The Avengers", vm.ConfidenceTooltip);
        Assert.Contains("#63", vm.ConfidenceTooltip);
        Assert.Contains("94%", vm.ConfidenceTooltip);
        Assert.Contains("volume run from 1963", vm.ConfidenceTooltip);
    }

    [Fact]
    public void ConfidenceTooltip_YearMismatchShowsHonestPenaltyInsteadOfFakeCheckmark()
    {
        // Regression: the tooltip used to print "✓ Year" for ANY candidate year, even when the
        // scoring applied a -0.40 severe-mismatch penalty — confusing rows like "50% but all ✓".
        var item = new BulkScrapeQueueItem
        {
            FilePath = "/tmp/Solo Leveling - 07.cbz",
            ParsedQuery = new ComicSearchQuery
            {
                Series = "Solo Leveling",
                IssueNumber = "7",
                Year = 2022
            },
            LocalCoverBytes = new byte[] { 1, 2, 3 },
            LocalCoverHash = 0xAAAAAAAAAAAAAAAAUL
        };

        var candidate = new ComicSearchResult
        {
            SeriesTitle = "Solo Leveling",
            IssueNumber = "7",
            CoverDate = "2025-04-01",
            VisualSimilarity = 0.86,
            MatchConfidence = 0.50
        };

        var vm = new InkTag.Gui.ViewModels.BulkScrapeItemViewModel(item);
        vm.MatchedCandidate = candidate;

        var tooltip = vm.ConfidenceTooltip;
        Assert.Contains("✓ Series", tooltip);
        Assert.Contains("✓ Issue", tooltip);
        Assert.Contains("✗ Year", tooltip);
        Assert.Contains("SEVERE MISMATCH", tooltip);
    }

    [Fact]
    public void CalculateConfidence_ExactSeriesAndIssueMatch_RecoversConfidenceFromContextFreeWizardScore()
    {
        // Regression: candidates fetched in the Series Search Wizard were scored against the
        // series-level query only (no issue number), freezing MatchConfidence at ~50 %. When the
        // anchor row adopts such a candidate it must be re-scored against the row's own query —
        // exact series + exact issue then yields a high confidence again.
        const ulong hash = 0x1F1F1F1F1F1F1F1FUL;

        var wizardStageCandidate = new ComicSearchResult
        {
            SeriesTitle = "Solo Leveling",
            IssueNumber = "7",
            CoverDate = "2023-04-01",
            CoverHash = hash
        };

        // Series-only query WITHOUT cover hash (exactly what the wizard does when fetching the
        // issue list — CalculateConfidence is called there without the local hash): no issue and
        // no visual bonus possible, confidence freezes at ~50 %.
        var seriesOnlyQuery = new ComicSearchQuery { Series = "Solo Leveling" };
        double contextFreeScore = ComicVineProvider.CalculateConfidence(wizardStageCandidate, seriesOnlyQuery);
        Assert.True(contextFreeScore < 0.8, $"Series-only scoring should be mediocre, was {contextFreeScore:P0}");

        // Row's own query (what the anchor adoption now uses): exact issue + exact year.
        var rowQuery = new ComicSearchQuery { Series = "Solo Leveling", IssueNumber = "7", Year = 2023 };
        double rescored = ComicVineProvider.CalculateConfidence(wizardStageCandidate, rowQuery, hash);
        Assert.True(rescored >= 0.95, $"Rescored confidence should be >= 95 %, was {rescored:P0}");
    }

    [Fact]
    public void BulkScrapeItemViewModel_HandlesTextOnlyAndNoCoverGracefully()
    {
        var itemNoCover = new BulkScrapeQueueItem
        {
            FilePath = "C:\\Comics\\The Avengers #048.cbz",
            ParsedQuery = new ComicSearchQuery { Series = "The Avengers", IssueNumber = "48" },
            LocalCoverBytes = Array.Empty<byte>(),
            LocalCoverHash = 0
        };

        var candidate = new ComicSearchResult
        {
            SeriesTitle = "The Avengers",
            IssueNumber = "48",
            MatchConfidence = 0.90
        };

        var vm = new InkTag.Gui.ViewModels.BulkScrapeItemViewModel(itemNoCover);
        vm.MatchedCandidate = candidate;

        Assert.Equal("No Local Cover", vm.VisualMatchLabel);
        Assert.Contains("Local comic archive does not contain a readable cover", vm.VisualMatchTooltip);
    }

    [Fact]
    public void BulkScrapeItemViewModel_DetectsCbrFormatAndProvidesConversionBadge()
    {
        var cbrItem = new BulkScrapeQueueItem
        {
            FilePath = "/comics/Transformers 12.cbr",
            ParsedQuery = new ComicSearchQuery { Series = "Transformers", IssueNumber = "12" }
        };

        var cbzItem = new BulkScrapeQueueItem
        {
            FilePath = "/comics/Transformers 12.cbz",
            ParsedQuery = new ComicSearchQuery { Series = "Transformers", IssueNumber = "12" }
        };

        var cbrVm = new InkTag.Gui.ViewModels.BulkScrapeItemViewModel(cbrItem);
        var cbzVm = new InkTag.Gui.ViewModels.BulkScrapeItemViewModel(cbzItem);

        Assert.True(cbrVm.IsCbr);
        Assert.Equal("CBR ➔ CBZ", cbrVm.FormatBadgeText);
        Assert.Contains("CBZ", cbrVm.FormatConversionTooltip);

        Assert.False(cbzVm.IsCbr);
    }

    [Fact]
    public async Task ProcessQueueAsync_DiscardsCoverBytesAfterHash_WhenConfigured()
    {
        string cbz1 = CreateTestCbzWithCover("Spawn #01.cbz");
        string cbz2 = CreateTestCbzWithCover("Spawn #02.cbz");

        try
        {
            var mockProvider = new MockScraperProvider();
            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            // Disposed explicitly: MetadataScraperService carries a debounced background cache
            // flush timer; disposing synchronously prevents cross-test async bleed into
            // process-global state (AppLogger/settings tests in the same assembly).
            using var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var queueService = new BulkScrapeQueueService(scraperService, null, settingsService);

            // 1. Process with DiscardCoverBytesAfterHash = true (default)
            var queue1 = queueService.CreateQueue(new[] { cbz1 });
            var optionsDiscard = new BulkScrapeOptions
            {
                DiscardCoverBytesAfterHash = true
            };
            await queueService.ProcessQueueAsync(queue1, optionsDiscard);

            Assert.NotEqual(0UL, queue1[0].LocalCoverHash);
            Assert.Null(queue1[0].LocalCoverBytes);
            Assert.Null(queue1[0].TrueCoverBytes);
            Assert.NotNull(queue1[0].LocalThumbnailBytes);
            Assert.NotEmpty(queue1[0].LocalThumbnailBytes!);

            // 2. Process with DiscardCoverBytesAfterHash = false
            var queue2 = queueService.CreateQueue(new[] { cbz2 });
            var optionsRetain = new BulkScrapeOptions
            {
                DiscardCoverBytesAfterHash = false
            };
            await queueService.ProcessQueueAsync(queue2, optionsRetain);

            Assert.NotEqual(0UL, queue2[0].LocalCoverHash);
            Assert.NotNull(queue2[0].LocalCoverBytes);
            Assert.NotEmpty(queue2[0].LocalCoverBytes!);
            Assert.NotNull(queue2[0].LocalThumbnailBytes);
            Assert.NotEmpty(queue2[0].LocalThumbnailBytes!);
        }
        finally
        {
            if (File.Exists(cbz1)) File.Delete(cbz1);
            if (File.Exists(cbz2)) File.Delete(cbz2);
        }
    }

    [Fact]
    public void BulkScrapeQueueItem_HoldsThumbnailBytes_EvenWithoutFullCoverBytes()
    {
        var item = new BulkScrapeQueueItem
        {
            FilePath = "test.cbz",
            LocalCoverBytes = null,
            LocalThumbnailBytes = new byte[] { 1, 2, 3 }
        };

        Assert.Null(item.LocalCoverBytes);
        Assert.NotNull(item.LocalThumbnailBytes);
        Assert.Equal(3, item.LocalThumbnailBytes.Length);
    }

    [Fact]
    public async Task RematchSelectedItemsWithSeriesAsync_RemarksAlreadyMatchedRows_AndAssignsOwnIssuePerRow()
    {
        string cbz1 = CreateTestCbzWithCover("Solo Leveling 001.cbz");
        string cbz2 = CreateTestCbzWithCover("Solo Leveling 002.cbz");

        try
        {
            var mockProvider = new MockScraperProvider
            {
                VolumeIssues = new List<ComicSearchResult>
                {
                    new ComicSearchResult { IssueId = "alt-101", SeriesTitle = "Solo Leveling: Altaverse", IssueNumber = "001", IssueTitle = "Altaverse One" },
                    new ComicSearchResult { IssueId = "alt-102", SeriesTitle = "Solo Leveling: Altaverse", IssueNumber = "002", IssueTitle = "Altaverse Two" }
                }
            };

            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            // Disposed explicitly: MetadataScraperService carries a debounced background cache
            // flush timer; disposing synchronously prevents cross-test async bleed into
            // process-global state (AppLogger/settings tests in the same assembly).
            using var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var queueService = new BulkScrapeQueueService(scraperService, null, settingsService);

            var queue = queueService.CreateQueue(new[] { cbz1, cbz2 });

            // Simulate rows that were already (wrongly) auto-matched to a different volume
            queue[0].Status = BulkScrapeItemStatus.Matched;
            queue[0].MatchedCandidate = new ComicSearchResult { IssueId = "wrong-1", SeriesTitle = "Solo Leveling (KR)", IssueNumber = "001", IssueTitle = "Korean Chapter 1" };
            queue[1].Status = BulkScrapeItemStatus.Matched;
            queue[1].MatchedCandidate = new ComicSearchResult { IssueId = "wrong-2", SeriesTitle = "Solo Leveling (KR)", IssueNumber = "002", IssueTitle = "Korean Chapter 2" };

            var options = new BulkScrapeOptions { ConfidenceThreshold = 0.35 };

            int matched = await queueService.RematchSelectedItemsWithSeriesAsync(
                queue, "4050-99999", "Solo Leveling: Altaverse", 2023, options);

            Assert.Equal(2, matched);
            // Each row must receive its own issue inside the chosen series
            Assert.Equal("Altaverse One", queue[0].MatchedCandidate?.IssueTitle);
            Assert.Equal("Altaverse Two", queue[1].MatchedCandidate?.IssueTitle);
            Assert.Equal(BulkScrapeItemStatus.Matched, queue[0].Status);
            Assert.Equal(BulkScrapeItemStatus.Matched, queue[1].Status);

            // Regression: shared candidate objects used to leak scores — after the last item was
            // ranked, earlier rows displayed the LAST item's MatchConfidence (e.g. 0% / 20%).
            // Every row must now keep the confidence computed against its OWN query.
            Assert.NotSame(queue[0].MatchedCandidate, queue[1].MatchedCandidate);
            Assert.True(queue[0].MatchedCandidate!.MatchConfidence >= 0.6,
                $"Row 1 confidence was clobbered: {queue[0].MatchedCandidate.MatchConfidence:P0}");
            Assert.True(queue[1].MatchedCandidate!.MatchConfidence >= 0.6,
                $"Row 2 confidence was clobbered: {queue[1].MatchedCandidate.MatchConfidence:P0}");
        }
        finally
        {
            if (File.Exists(cbz1)) File.Delete(cbz1);
            if (File.Exists(cbz2)) File.Delete(cbz2);
        }
    }

    [Fact]
    public async Task RematchSelectedItemsWithSeriesAsync_SkipsAlreadySavedItems()
    {
        string cbz1 = CreateTestCbzWithCover("Solo Leveling 001.cbz");

        try
        {
            var mockProvider = new MockScraperProvider
            {
                VolumeIssues = new List<ComicSearchResult>
                {
                    new ComicSearchResult { IssueId = "alt-101", SeriesTitle = "Solo Leveling: Altaverse", IssueNumber = "001", IssueTitle = "Altaverse One" }
                }
            };

            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            // Disposed explicitly: MetadataScraperService carries a debounced background cache
            // flush timer; disposing synchronously prevents cross-test async bleed into
            // process-global state (AppLogger/settings tests in the same assembly).
            using var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var queueService = new BulkScrapeQueueService(scraperService, null, settingsService);

            var queue = queueService.CreateQueue(new[] { cbz1 });
            queue[0].Status = BulkScrapeItemStatus.Saved;
            queue[0].MatchedCandidate = new ComicSearchResult { IssueId = "saved-1", SeriesTitle = "Solo Leveling (KR)", IssueNumber = "001", IssueTitle = "Already Saved" };

            var options = new BulkScrapeOptions { ConfidenceThreshold = 0.35 };

            int matched = await queueService.RematchSelectedItemsWithSeriesAsync(
                queue, "4050-99999", "Solo Leveling: Altaverse", 2023, options);

            Assert.Equal(0, matched);
            Assert.Equal("Already Saved", queue[0].MatchedCandidate?.IssueTitle);
        }
        finally
        {
            if (File.Exists(cbz1)) File.Delete(cbz1);
        }
    }

    [Fact]
    public async Task RematchUnmatchedItemsWithSeriesAsync_DoesNotTouchAlreadyMatchedItems()
    {
        string cbz1 = CreateTestCbzWithCover("Solo Leveling 001.cbz");

        try
        {
            var mockProvider = new MockScraperProvider
            {
                VolumeIssues = new List<ComicSearchResult>
                {
                    new ComicSearchResult { IssueId = "alt-101", SeriesTitle = "Solo Leveling: Altaverse", IssueNumber = "001", IssueTitle = "Altaverse One" }
                }
            };

            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            // Disposed explicitly: MetadataScraperService carries a debounced background cache
            // flush timer; disposing synchronously prevents cross-test async bleed into
            // process-global state (AppLogger/settings tests in the same assembly).
            using var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var queueService = new BulkScrapeQueueService(scraperService, null, settingsService);

            var queue = queueService.CreateQueue(new[] { cbz1 });
            queue[0].Status = BulkScrapeItemStatus.Matched;
            queue[0].MatchedCandidate = new ComicSearchResult { IssueId = "keep-1", SeriesTitle = "Solo Leveling (KR)", IssueNumber = "001", IssueTitle = "Keep Me" };

            var options = new BulkScrapeOptions { ConfidenceThreshold = 0.35 };

            int matched = await queueService.RematchUnmatchedItemsWithSeriesAsync(
                queue, "4050-99999", "Solo Leveling: Altaverse", 2023, options);

            Assert.Equal(0, matched);
            Assert.Equal("Keep Me", queue[0].MatchedCandidate?.IssueTitle);
        }
        finally
        {
            if (File.Exists(cbz1)) File.Delete(cbz1);
        }
    }

    [Fact]
    public async Task ApplyMatchedMetadataAsync_AutoMatchedItem_KeepsPublisherNeutral()
    {
        // Provenance gate: an automatic queue match cannot reliably identify the publisher
        // edition (reprints share near-identical covers), so Publisher/Imprint must NOT be
        // written — all other fields are applied as usual.
        string cbz = CreateTestCbzWithCover("Solo Leveling - 04.cbz", title: "Original");

        try
        {
            var mockProvider = new MockScraperProvider
            {
                FetchedMetadata = new ComicInfo
                {
                    Title = "Volume 4",
                    Series = "Solo Leveling",
                    Number = "4",
                    Publisher = "Some Foreign Edition",
                    Imprint = "Wrong Imprint"
                }
            };

            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var editor = new MetadataEditor();
            var queueService = new BulkScrapeQueueService(scraperService, editor, settingsService);

            var queue = queueService.CreateQueue(new[] { cbz });
            queue[0].MatchedCandidate = new ComicSearchResult { IssueId = "4000-104", SeriesTitle = "Solo Leveling", IssueNumber = "4" };
            queue[0].VolumeUserChosen = false;
            queue[0].IsSelected = true;

            int saved = await queueService.ApplyMatchedMetadataAsync(queue, ScrapeMergeMode.OverwriteAll);
            Assert.Equal(1, saved);

            var updated = editor.ReadMetadata(cbz);
            Assert.True(string.IsNullOrWhiteSpace(updated.Publisher),
                $"Automatic matches must not write Publisher, got '{updated.Publisher}'");
            Assert.True(string.IsNullOrWhiteSpace(updated.Imprint),
                $"Automatic matches must not write Imprint, got '{updated.Imprint}'");
            Assert.Equal("Solo Leveling", updated.Series);
        }
        finally
        {
            if (File.Exists(cbz)) File.Delete(cbz);
        }
    }

    [Fact]
    public async Task ApplyMatchedMetadataAsync_UserChosenVolume_WritesPublisher()
    {
        // Counterpart of the provenance gate: when the user explicitly picked the volume
        // (wizard / rematch-with-chosen-series / manual confirmation), the volume's
        // Publisher/Imprint are trustworthy and must be written.
        string cbz = CreateTestCbzWithCover("Solo Leveling - 08.cbz", title: "Original");

        try
        {
            var mockProvider = new MockScraperProvider
            {
                FetchedMetadata = new ComicInfo
                {
                    Title = "Band 8",
                    Series = "Solo Leveling - Altaverse",
                    Number = "8",
                    Publisher = "Altraverse",
                    Imprint = "Comic Extra"
                }
            };

            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var editor = new MetadataEditor();
            var queueService = new BulkScrapeQueueService(scraperService, editor, settingsService);

            var queue = queueService.CreateQueue(new[] { cbz });
            queue[0].MatchedCandidate = new ComicSearchResult { IssueId = "4000-108", SeriesTitle = "Solo Leveling - Altaverse", IssueNumber = "8" };
            queue[0].VolumeUserChosen = true;
            queue[0].IsSelected = true;

            int saved = await queueService.ApplyMatchedMetadataAsync(queue, ScrapeMergeMode.OverwriteAll);
            Assert.Equal(1, saved);

            var updated = editor.ReadMetadata(cbz);
            Assert.Equal("Altraverse", updated.Publisher);
            Assert.Equal("Comic Extra", updated.Imprint);
        }
        finally
        {
            if (File.Exists(cbz)) File.Delete(cbz);
        }
    }

    [Fact]
    public async Task RematchUnmatchedItemsWithSeriesAsync_MarksUserChosenVolumeOnMatchedRows()
    {
        // Publisher provenance pin: a rematch always runs against a volume the user explicitly
        // picked in the Series Search Wizard, so matched rows must carry VolumeUserChosen to
        // open the save-time Publisher gate. If a future refactor of the rematch pipeline drops
        // this flag, wizard-selected rows would silently lose their Publisher again.
        string cbz1 = CreateTestCbzWithCover("Solo Leveling 001.cbz");

        try
        {
            var mockProvider = new MockScraperProvider
            {
                VolumeIssues = new List<ComicSearchResult>
                {
                    new ComicSearchResult { IssueId = "alt-101", SeriesTitle = "Solo Leveling: Altaverse", IssueNumber = "001", IssueTitle = "Altaverse One" }
                }
            };

            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            using var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var queueService = new BulkScrapeQueueService(scraperService, null, settingsService);

            var queue = queueService.CreateQueue(new[] { cbz1 });
            queue[0].Status = BulkScrapeItemStatus.Unmatched;
            queue[0].MatchedCandidate = null;

            var options = new BulkScrapeOptions { ConfidenceThreshold = 0.35 };

            int matched = await queueService.RematchUnmatchedItemsWithSeriesAsync(
                queue, "4050-99999", "Solo Leveling: Altaverse", 2023, options);

            Assert.Equal(1, matched);
            Assert.True(queue[0].VolumeUserChosen,
                "Wizard-driven rematch must mark rows as user-chosen so the Publisher gate opens");
        }
        finally
        {
            if (File.Exists(cbz1)) File.Delete(cbz1);
        }
    }

    [Fact]
    public async Task ApplyMatchedMetadataAsync_AfterFailedSaveAndRematch_WritesNewIssue()
    {
        string cbz = CreateTestCbzWithCover($"Rematch {Guid.NewGuid():N}.cbz");
        string hidden = cbz + ".hidden";
        try
        {
            var mockProvider = new MockScraperProvider { FetchedMetadata = new ComicInfo { Title = "Old Issue" } };
            var settingsService = new AppSettingsService();
            settingsService.Settings.ComicVineApiKey = "mock_key";
            using var scraperService = new MetadataScraperService(settingsService, mockProvider);
            var queueService = new BulkScrapeQueueService(scraperService, null, settingsService);
            var queue = queueService.CreateQueue(new[] { cbz });
            queue[0].MatchedCandidate = new ComicSearchResult { IssueId = "old" };

            // Metadata is fetched, then the write fails because the file is gone
            File.Move(cbz, hidden);
            Assert.Equal(0, await queueService.ApplyMatchedMetadataAsync(queue, ScrapeMergeMode.OverwriteAll));
            File.Move(hidden, cbz);

            mockProvider.FetchedMetadata = new ComicInfo { Title = "New Issue" };
            queue[0].MatchedCandidate = new ComicSearchResult { IssueId = "new" };
            Assert.Equal(1, await queueService.ApplyMatchedMetadataAsync(queue, ScrapeMergeMode.OverwriteAll));

            Assert.Equal("New Issue", new MetadataEditor().ReadMetadata(cbz).Title);
        }
        finally
        {
            if (File.Exists(cbz)) File.Delete(cbz);
            if (File.Exists(hidden)) File.Delete(hidden);
        }
    }
}
