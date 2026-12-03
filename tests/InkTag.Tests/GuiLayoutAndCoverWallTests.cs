using System;
using System.IO;
using InkTag.Core;
using InkTag.Core.Configuration;
using InkTag.Gui.ViewModels;
using Xunit;

namespace InkTag.Tests;

public class GuiLayoutAndCoverWallTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _settingsPath;

    public GuiLayoutAndCoverWallTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"inktag_gui_layout_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settingsPath = Path.Combine(_tempDir, "settings.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }

    [Fact]
    public void MainWindowViewModel_FreshSettings_DefaultsToOverviewWithRailVisible()
    {
        var settingsService = new AppSettingsService(_settingsPath);
        using var vm = new MainWindowViewModel(settingsService);

        Assert.Equal(MainWindowViewMode.Overview, vm.ActiveViewMode);
        Assert.True(vm.IsOverviewView);
        Assert.False(vm.IsWorkspaceView);
        Assert.True(vm.IsRailVisible);
    }

    [Fact]
    public void MainWindowViewModel_PersistsActiveViewModeAndRailState_AcrossRestarts()
    {
        var settingsService1 = new AppSettingsService(_settingsPath);
        using (var vm1 = new MainWindowViewModel(settingsService1))
        {
            vm1.ShowCoverWallViewCommand.Execute(null);
            vm1.ToggleRailCommand.Execute(null);

            Assert.Equal(MainWindowViewMode.CoverWall, vm1.ActiveViewMode);
            Assert.False(vm1.IsRailVisible);
        }

        // Simulate app restart with fresh AppSettingsService & MainWindowViewModel
        var settingsService2 = new AppSettingsService(_settingsPath);
        using var vm2 = new MainWindowViewModel(settingsService2);

        Assert.Equal(MainWindowViewMode.CoverWall, vm2.ActiveViewMode);
        Assert.True(vm2.IsCoverWallView);
        Assert.True(vm2.IsWorkspaceView);
        Assert.False(vm2.IsRailVisible);
    }

    [Fact]
    public void MainWindowViewModel_InvalidLastActiveViewMode_FallsBackToOverview()
    {
        var settingsService = new AppSettingsService(_settingsPath);
        settingsService.Settings.LastActiveViewMode = "NonExistentMode";
        settingsService.SaveSettings(settingsService.Settings);

        var reloadedService = new AppSettingsService(_settingsPath);
        using var vm = new MainWindowViewModel(reloadedService);

        Assert.Equal(MainWindowViewMode.Overview, vm.ActiveViewMode);
    }

    [Fact]
    public void MainWindowViewModel_CoverCardWidth_UpdatesHeightProportionally()
    {
        var settingsService = new AppSettingsService(_settingsPath);
        using var vm = new MainWindowViewModel(settingsService);

        vm.CoverCardWidth = 240;
        Assert.Equal(Math.Round(240 * 1.45), vm.CoverCardHeight);
    }

    [Fact]
    public void MainWindowViewModel_CoverWallSortMode_SortsDisplayedComics()
    {
        var settingsService = new AppSettingsService(_settingsPath);
        using var vm = new MainWindowViewModel(settingsService);

        var c1 = new ComicItemViewModel("/tmp/b.cbz", new ComicInfo { Series = "Zeta", Number = "10", Publisher = "Marvel" }, true);
        var c2 = new ComicItemViewModel("/tmp/a.cbz", new ComicInfo { Series = "Alpha", Number = "2", Publisher = "DC" }, true);
        var c3 = new ComicItemViewModel("/tmp/c.cbz", new ComicInfo(), false); // Untagged

        vm.Comics.Add(c1);
        vm.Comics.Add(c2);
        vm.Comics.Add(c3);

        vm.CoverWallSortMode = CoverWallSortMode.Series;
        Assert.Equal(c2, vm.DisplayedComics[0]);
        Assert.Equal(c1, vm.DisplayedComics[1]);

        vm.CoverWallSortMode = CoverWallSortMode.UntaggedFirst;
        Assert.Equal(c3, vm.DisplayedComics[0]);

        vm.CoverWallSortMode = CoverWallSortMode.Publisher;
        Assert.Equal(c2, vm.DisplayedComics[0]); // DC before Marvel
        Assert.Equal(c1, vm.DisplayedComics[1]);
    }

    [Fact]
    public void MainWindowViewModel_CoverWallCardSelectionAndRailFilter_PreservesCoverWallMode()
    {
        var settingsService = new AppSettingsService(_settingsPath);
        using var vm = new MainWindowViewModel(settingsService);
        vm.ShowCoverWallViewCommand.Execute(null);

        var comic = new ComicItemViewModel("/tmp/issue1.cbz", new ComicInfo { Series = "Saga", Number = "1" }, true);
        vm.Comics.Add(comic);

        vm.IsInspectorVisible = false;
        vm.SelectCoverCard(comic);
        Assert.Equal(comic, vm.ActiveComic);
        Assert.False(vm.IsInspectorVisible);

        vm.InspectCoverCard(comic);
        Assert.Equal(comic, vm.ActiveComic);
        Assert.True(vm.IsInspectorVisible);

        vm.FilterBySeries("Saga");
        Assert.Equal(MainWindowViewMode.CoverWall, vm.ActiveViewMode);
    }

    [Fact]
    public void MainWindowViewModel_ActiveComic_TogglesIsActiveOnSelectionChange()
    {
        var settingsService = new AppSettingsService(_settingsPath);
        using var vm = new MainWindowViewModel(settingsService);

        var c1 = new ComicItemViewModel("/tmp/1.cbz", new ComicInfo { Series = "Batman", Number = "1" }, true);
        var c2 = new ComicItemViewModel("/tmp/2.cbz", new ComicInfo { Series = "Batman", Number = "2" }, true);
        vm.Comics.Add(c1);
        vm.Comics.Add(c2);

        vm.SelectCoverCard(c1);
        Assert.True(c1.IsActive);
        Assert.False(c2.IsActive);

        vm.SelectCoverCard(c2);
        Assert.False(c1.IsActive);
        Assert.True(c2.IsActive);

        vm.ActiveComic = null;
        Assert.False(c2.IsActive);
    }

    [Fact]
    public void ComicItemViewModel_LastMatchConfidence_FormatsCoverMatchBadge()
    {
        var comic = new ComicItemViewModel("/tmp/1.cbz", new ComicInfo { Series = "Saga" }, true);

        Assert.False(comic.HasMatchConfidence);
        Assert.Equal(string.Empty, comic.MatchConfidenceBadgeText);

        comic.LastMatchConfidence = 0.942;
        Assert.True(comic.HasMatchConfidence);
        Assert.Equal("Cover 94%", comic.MatchConfidenceBadgeText);

        comic.LastMatchConfidence = null;
        Assert.False(comic.HasMatchConfidence);
    }

    [Fact]
    public void MainWindowViewModel_CoverWallRows_ChunksAndReflowsOnViewportOrCardWidthChange()
    {
        var settingsService = new AppSettingsService(_settingsPath);
        using var vm = new MainWindowViewModel(settingsService);

        for (int i = 1; i <= 10; i++)
        {
            vm.Comics.Add(new ComicItemViewModel($"/tmp/{i}.cbz", new ComicInfo { Series = "X-Men", Number = i.ToString() }, true));
        }

        // Viewport 800px with 180px card + 12px spacing => floor(812 / 192) = 4 columns => 3 rows (4, 4, 2)
        vm.UpdateCoverWallViewportWidth(800);
        Assert.Equal(4, vm.CoverWallColumns);
        Assert.Equal(3, vm.CoverWallRows.Count);
        Assert.Equal(4, vm.CoverWallRows[0].Count);
        Assert.Equal(2, vm.CoverWallRows[2].Count);

        // Zoom in to 300px card => floor(812 / 312) = 2 columns => 5 rows of 2
        vm.CoverCardWidth = 300;
        Assert.Equal(2, vm.CoverWallColumns);
        Assert.Equal(5, vm.CoverWallRows.Count);
        Assert.Equal(2, vm.CoverWallRows[4].Count);
    }
}
