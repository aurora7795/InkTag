using System.Collections.Generic;
using System.Linq;
using InkTag.Core.Scrapers;
using Xunit;

namespace InkTag.Tests;

public class VolumeRankingTests
{
    private static SeriesSearchResult Vol(string id, string title, int? year, int? count = null) =>
        new() { VolumeId = id, SeriesTitle = title, StartYear = year, CountOfIssues = count };

    [Fact]
    public void ExactTitleBeatsNewerDifferentlyNamedVolume()
    {
        var volumes = new List<SeriesSearchResult>
        {
            Vol("1", "Batman Family", 2017, 20),
            Vol("2", "Batman", 2016, 100),
            Vol("3", "Batman", 2011, 52),
        };

        var ranked = ComicVineProvider.RankVolumes(volumes, new ComicSearchQuery { Series = "Batman", Year = 2017 });

        Assert.Equal("2", ranked[0].VolumeId);
        Assert.DoesNotContain(ranked, v => v.VolumeId == "1");
    }

    [Fact]
    public void NoYear_PrefersLargestExactTitleVolumes()
    {
        var volumes = new List<SeriesSearchResult>
        {
            Vol("1", "Batman: The Dark Knight", 2011, 99),
            Vol("2", "Batman", 1940, 713),
            Vol("3", "Batman", 2016, 100),
        };

        var ranked = ComicVineProvider.RankVolumes(volumes, new ComicSearchQuery { Series = "Batman" });

        Assert.Equal(new[] { "2", "3" }, ranked.Select(v => v.VolumeId).ToArray());
    }

    [Fact]
    public void LeadingTheAndPunctuationAreIgnored()
    {
        var volumes = new List<SeriesSearchResult> { Vol("1", "The Batman", 2016), Vol("2", "Superman", 2016) };

        var ranked = ComicVineProvider.RankVolumes(volumes, new ComicSearchQuery { Series = "Batman", Year = 2016 });

        Assert.Equal("1", ranked[0].VolumeId);
    }

    [Fact]
    public void FallsBackToContainsThenAnything()
    {
        var volumes = new List<SeriesSearchResult> { Vol("1", "Batman Eternal", 2014), Vol("2", "Superman", 2014) };

        var ranked = ComicVineProvider.RankVolumes(volumes, new ComicSearchQuery { Series = "Batman", Year = 2014 });

        Assert.Single(ranked);
        Assert.Equal("1", ranked[0].VolumeId);
    }
}
