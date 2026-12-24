using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using InkTag.Core;
using InkTag.Core.Configuration;
using InkTag.Core.Scrapers;
using Xunit;

namespace InkTag.Tests;

[Collection("ProcessStateTests")]
public class MatchingRegressionTests
{
    private sealed class TwoVolumeProvider : IMetadataScraperProvider
    {
        public string ProviderName => "Test";
        public bool RequiresApiKey => false;
        public bool SupportsSeriesSearch => true;

        public Task<IEnumerable<ComicSearchResult>> SearchAsync(ComicSearchQuery query, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(Enumerable.Empty<ComicSearchResult>());

        public Task<ComicInfo> FetchComicMetadataAsync(string issueId, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new ComicInfo());

        public Task<IEnumerable<SeriesSearchResult>> SearchSeriesAsync(string seriesTitle, string apiKey, CancellationToken ct = default) =>
            Task.FromResult<IEnumerable<SeriesSearchResult>>(new[]
            {
                new SeriesSearchResult { VolumeId = "beyond", SeriesTitle = "Batman Beyond", StartYear = 2017 },
                new SeriesSearchResult { VolumeId = "batman", SeriesTitle = "Batman", StartYear = 2016 }
            });

        public Task<IEnumerable<ComicSearchResult>> FetchSeriesIssuesAsync(string volumeId, string apiKey, int page = 1, int pageSize = 50, ComicSearchQuery? query = null, CancellationToken ct = default) =>
            Task.FromResult<IEnumerable<ComicSearchResult>>(new[]
            {
                new ComicSearchResult
                {
                    IssueId = volumeId, VolumeId = volumeId, IssueNumber = "12", CoverDate = "2017-01-01",
                    SeriesTitle = volumeId == "batman" ? "Batman" : "Batman Beyond"
                }
            });
    }

    private sealed class RoutingHandler(Func<string, string> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respond(request.RequestUri!.ToString())) });
    }

    [Fact]
    public async Task BulkQueue_PrefersExactSeriesTitleOverNewerLookalike()
    {
        string dir = Path.Combine(Path.GetTempPath(), "InkTagMatch_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string comic = Path.Combine(dir, "Batman 012 (2017).cbz");
            using (var zip = ZipFile.Open(comic, ZipArchiveMode.Create)) zip.CreateEntry("001.txt");

            var settings = new AppSettingsService(Path.Combine(dir, "settings.json"));
            settings.Settings.ComicVineApiKey = "test";
            using var scraper = new MetadataScraperService(settings, new TwoVolumeProvider());
            var service = new BulkScrapeQueueService(scraper, new MetadataEditor(), settings);
            var queue = service.CreateQueue(new[] { comic });

            await service.ProcessQueueAsync(queue, new BulkScrapeOptions { ConfidenceThreshold = 0.85 });

            Assert.Equal(BulkScrapeItemStatus.Matched, queue[0].Status);
            Assert.Equal("Batman", queue[0].MatchedCandidate!.SeriesTitle);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static double Score(string candidateNumber, int differingBits)
    {
        var candidate = new ComicSearchResult
        {
            SeriesTitle = "Batman", IssueNumber = candidateNumber, CoverDate = "2017-01-01",
            CoverHash = ulong.MaxValue << differingBits
        };
        var query = new ComicSearchQuery { Series = "Batman", IssueNumber = "12", Year = 2017 };
        return ComicVineProvider.CalculateConfidence(candidate, query, ulong.MaxValue);
    }

    [Fact]
    public void Confidence_WrongIssueNumberNeverBeatsTheRightOne()
    {
        for (int bits = 0; bits < 40; bits++)
        {
            Assert.True(Score("13", bits) < 0.70, $"Wrong issue auto-matched with {bits} differing bits");
            Assert.True(Score("12", bits) >= 0.95, $"Right issue lost confidence with {bits} differing bits");
        }
    }

    [Theory]
    [InlineData("-1", "-1")]
    [InlineData("-01", "-1")]
    [InlineData("Annual 1", "annual 1")]
    [InlineData("Annual-01", "annual 1")]
    [InlineData("\u00BD", "0.5")]
    [InlineData("1/2", "0.5")]
    [InlineData("0.5", "0.5")]
    [InlineData("1\u00BD", "1.5")]
    [InlineData("1.0", "1")]
    [InlineData("Issue #007", "7")]
    [InlineData("1.MU", "1.mu")]
    public void NormalizeIssueNumber_KeepsDistinctIssuesDistinct(string input, string expected)
    {
        Assert.Equal(expected, ComicVineProvider.NormalizeIssueNumber(input));
    }

    [Theory]
    [InlineData("-1", "1", "Uncanny X-Men", false)]
    [InlineData("Annual 1", "1", "Batman", false)]
    [InlineData("Annual 1", "1", "Batman Annual", true)]
    [InlineData("007", "7", "Batman", true)]
    [InlineData("", "", "Batman", false)]
    public void IssueNumbersMatch_ComparesIdentity(string wanted, string candidate, string series, bool expected)
    {
        Assert.Equal(expected, ComicVineProvider.IssueNumbersMatch(wanted, candidate, series));
    }

    [Theory]
    [InlineData("{\"status_code\":1,\"results\":{\"publisher\":{\"name\":\"DC Comics\"}}}", "DC Comics")]
    [InlineData("{\"status_code\":1,\"results\":{\"publisher\":null}}", null)]
    [InlineData("not json", null)]
    public async Task FetchMetadata_GetsPublisherFromVolume_WithoutFailingTheMatch(string volumeJson, string? expected)
    {
        var handler = new RoutingHandler(url => url.Contains("/volume/4050-9/")
            ? volumeJson
            : "{\"status_code\":1,\"results\":{\"id\":5,\"name\":\"T\",\"volume\":{\"id\":9,\"name\":\"Batman\"}}}");
        var provider = new ComicVineProvider(new RateLimitedHttpClient(new HttpClient(handler)));

        var comic = await provider.FetchComicMetadataAsync("5", "key");

        Assert.Equal("Batman", comic.Series);
        Assert.Equal(expected, comic.Publisher);
    }
}
