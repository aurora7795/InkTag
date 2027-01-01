using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using InkTag.Core;
using InkTag.Core.Configuration;
using InkTag.Core.Scrapers;
using InkTag.Gui.ViewModels;
using Xunit;

namespace InkTag.Tests;

[Collection("ProcessStateTests")]
public class TaggingWorkspaceViewModelTests
{
    private sealed class StubProvider : IMetadataScraperProvider
    {
        public string ProviderName => "Stub";
        public bool RequiresApiKey => false;
        public bool SupportsSeriesSearch => false;

        public Task<IEnumerable<ComicSearchResult>> SearchAsync(ComicSearchQuery query, string apiKey, CancellationToken ct = default) =>
            Task.FromResult<IEnumerable<ComicSearchResult>>(new[]
            {
                new ComicSearchResult { IssueId = "low", SeriesTitle = "Other", IssueNumber = "1", MatchConfidence = 0.2 },
                new ComicSearchResult { IssueId = "high", SeriesTitle = "Batman", IssueNumber = "1", MatchConfidence = 0.9 }
            });

        public Task<ComicInfo> FetchComicMetadataAsync(string issueId, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new ComicInfo { Series = "Batman", Title = "Online Title", Publisher = "DC" });

        public Task<IEnumerable<SeriesSearchResult>> SearchSeriesAsync(string seriesTitle, string apiKey, CancellationToken ct = default) =>
            Task.FromResult<IEnumerable<SeriesSearchResult>>(Array.Empty<SeriesSearchResult>());

        public Task<IEnumerable<ComicSearchResult>> FetchSeriesIssuesAsync(string volumeId, string apiKey, int page = 1, int pageSize = 50, ComicSearchQuery? query = null, CancellationToken ct = default) =>
            Task.FromResult<IEnumerable<ComicSearchResult>>(Array.Empty<ComicSearchResult>());
    }

    private static MetadataScraperService NewScraper()
    {
        var settings = new AppSettingsService();
        settings.Settings.ComicVineApiKey = "mock_key";
        return new MetadataScraperService(settings, new StubProvider());
    }

    private static ComicItemViewModel Comic(string name) =>
        new($"/tmp/{name}.cbz", new ComicInfo { Series = "Batman", Number = "1", Title = "Local Title" });

    [Fact]
    public async Task Start_RanksCandidatesAndSelectsBest()
    {
        using var scraper = NewScraper();
        using var ws = new TaggingWorkspaceViewModel(scraper, new[] { Comic("a"), Comic("b") });
        await ws.StartAsync();

        Assert.Equal("high", ws.Candidates[0].Result.IssueId);
        Assert.Same(ws.Candidates[0], ws.SelectedCandidate);
        Assert.Equal("Reviewing 1 of 2", ws.ProgressText);
    }

    [Fact]
    public async Task FillMissing_PreselectsOnlyEmptyFields_OverwriteSelectsDifferences()
    {
        using var scraper = NewScraper();
        using var ws = new TaggingWorkspaceViewModel(scraper, new[] { Comic("a") });
        await ws.StartAsync();
        await WaitForDiffs(ws);

        Assert.True(ws.FieldDiffs.Single(f => f.FieldName == "Publisher").IsSelected);
        Assert.False(ws.FieldDiffs.Single(f => f.FieldName == "Title").IsSelected);

        ws.MergeMode = WorkspaceMergeMode.Overwrite;
        Assert.True(ws.FieldDiffs.Single(f => f.FieldName == "Title").IsSelected);
    }

    [Fact]
    public async Task ApplyAndNext_AppliesCheckedFieldsMarksDirtyAndAdvances()
    {
        using var scraper = NewScraper();
        var first = Comic("a");
        var second = Comic("b");
        using var ws = new TaggingWorkspaceViewModel(scraper, new[] { first, second });
        await ws.StartAsync();
        await WaitForDiffs(ws);

        await ws.ApplyAndNextCommand.ExecuteAsync(null);

        Assert.Equal("DC", first.ToModel().Publisher);
        Assert.Equal("Local Title", first.ToModel().Title); // unchecked field kept
        Assert.True(first.IsDirty);
        Assert.Equal(1, ws.CurrentIndex);
        Assert.Equal(1, ws.AppliedCount);
        Assert.Equal("Reviewing 2 of 2", ws.ProgressText);
    }

    [Fact]
    public async Task Skip_LeavesComicUntouchedAndFinishesBatch()
    {
        using var scraper = NewScraper();
        var only = Comic("a");
        using var ws = new TaggingWorkspaceViewModel(scraper, new[] { only });
        bool finished = false;
        ws.Finished += () => finished = true;
        await ws.StartAsync();

        await ws.SkipCommand.ExecuteAsync(null);

        Assert.False(only.IsDirty);
        Assert.True(ws.IsFinished);
        Assert.True(finished);
        Assert.Equal("Done: 0 applied, 1 skipped", ws.ProgressText);
    }

    [Fact]
    public async Task PageNavigator_ShowsPageCount_AndSwitchingRecomputesSimilarity()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "inktag-nav-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            string path = System.IO.Path.Combine(dir, "a.cbz");
            System.IO.File.WriteAllText(path, "x");
            var comic = new ComicItemViewModel(path, new ComicInfo { Series = "Batman", Number = "1" });

            using var scraper = NewScraper();
            using var ws = new TaggingWorkspaceViewModel(scraper, new[] { comic })
            {
                PageCounter = _ => 3,
                PageLoader = (_, _, _) => Task.FromResult<(Avalonia.Media.Imaging.Bitmap?, ulong)>((null, 0xFFUL))
            };
            await ws.StartAsync();

            Assert.True(ws.HasMultiplePages);
            Assert.Equal("Page 1/3", ws.PageDisplayStatus);
            Assert.False(ws.PreviousPageCommand.CanExecute(null));

            // Give a candidate a known cover hash so similarity is measurable.
            var candidate = ws.Candidates[0];
            candidate.CoverHash = 0xFFUL;
            Assert.Null(candidate.VisualSimilarity);

            await ws.NextPageCommand.ExecuteAsync(null);

            Assert.Equal("Page 2/3", ws.PageDisplayStatus);
            Assert.True(ws.RemoveIntroPage);
            Assert.Equal(1.0, candidate.VisualSimilarity);
            Assert.True(ws.PreviousPageCommand.CanExecute(null));

            await ws.PreviousPageCommand.ExecuteAsync(null);
            Assert.Equal("Page 1/3", ws.PageDisplayStatus);
        }
        finally
        {
            System.IO.Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task PageNavigator_HiddenForSinglePageOrMissingFile()
    {
        using var scraper = NewScraper();
        using var ws = new TaggingWorkspaceViewModel(scraper, new[] { Comic("a") });
        await ws.StartAsync();

        Assert.False(ws.HasMultiplePages);
        Assert.Equal("Page 1/1", ws.PageDisplayStatus);
        Assert.False(ws.NextPageCommand.CanExecute(null));
    }

    private static async Task WaitForDiffs(TaggingWorkspaceViewModel ws)
    {
        for (int i = 0; i < 100 && ws.FieldDiffs.Count == 0; i++) await Task.Delay(20);
        Assert.NotEmpty(ws.FieldDiffs);
    }
}
