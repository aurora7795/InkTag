using System;
using System.IO;
using InkTag.Core;
using InkTag.Core.Configuration;
using InkTag.Gui.ViewModels;
using Xunit;

namespace InkTag.Tests;

public class ResponsiveLayoutTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"inktag_layout_{Guid.NewGuid():N}");

    public ResponsiveLayoutTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
    }

    private MainWindowViewModel NewVm() =>
        new(new AppSettingsService(Path.Combine(_tempDir, "settings.json")));

    [Theory]
    [InlineData(1600, WindowWidthTier.Full)]
    [InlineData(1300, WindowWidthTier.Full)]
    [InlineData(1299, WindowWidthTier.Compact)]
    [InlineData(1000, WindowWidthTier.Compact)]
    [InlineData(999, WindowWidthTier.Narrow)]
    [InlineData(800, WindowWidthTier.Narrow)]
    public void FromWidth_MapsToExpectedTier(double width, WindowWidthTier expected) =>
        Assert.Equal(expected, WindowWidthTiers.FromWidth(width));

    [Fact]
    public void FullAndCompact_UseUserPreferenceForPanes()
    {
        var vm = NewVm();
        vm.IsRailVisible = true;
        vm.IsInspectorVisible = false;

        vm.WidthTier = WindowWidthTier.Compact;

        Assert.True(vm.EffectiveRailVisible);
        Assert.False(vm.EffectiveInspectorVisible);
        Assert.False(vm.ShowToolbarLabels);
        Assert.Equal("Recursive", vm.RecursiveCheckBoxLabel);
    }

    [Fact]
    public void Narrow_PanesStartClosedAndDoNotTouchPersistedPreferences()
    {
        var vm = NewVm();
        vm.IsRailVisible = true;
        vm.IsInspectorVisible = true;

        vm.WidthTier = WindowWidthTier.Narrow;

        Assert.False(vm.EffectiveRailVisible);
        Assert.False(vm.EffectiveInspectorVisible);
        Assert.True(vm.IsRailVisible);
        Assert.True(vm.IsInspectorVisible);
        Assert.False(vm.ShowRailSplitter);
        Assert.False(vm.ShowInspectorSplitter);
    }

    [Fact]
    public void Narrow_ToggleRailOpensOverlayWithoutChangingPreference()
    {
        var vm = NewVm();
        vm.IsRailVisible = true;
        vm.WidthTier = WindowWidthTier.Narrow;

        vm.ToggleRail();

        Assert.True(vm.EffectiveRailVisible);
        Assert.True(vm.IsRailVisible);

        vm.ToggleRail();
        Assert.False(vm.EffectiveRailVisible);
        Assert.True(vm.IsRailVisible);
    }

    [Fact]
    public void Narrow_OpeningOneOverlayClosesTheOther()
    {
        var vm = NewVm();
        vm.WidthTier = WindowWidthTier.Narrow;

        vm.ToggleInspector();
        Assert.True(vm.EffectiveInspectorVisible);

        vm.ToggleRail();
        Assert.True(vm.EffectiveRailVisible);
        Assert.False(vm.EffectiveInspectorVisible);
    }

    [Fact]
    public void Narrow_SelectingComicOpensInspectorOverlay()
    {
        var vm = NewVm();
        vm.WidthTier = WindowWidthTier.Narrow;
        vm.IsRailOverlayOpen = true;

        vm.ActiveComic = new ComicItemViewModel(Path.Combine(_tempDir, "a.cbz"), new ComicInfo());

        Assert.True(vm.EffectiveInspectorVisible);
        Assert.False(vm.EffectiveRailVisible);
    }

    [Fact]
    public void LeavingNarrow_ClosesOverlays()
    {
        var vm = NewVm();
        vm.WidthTier = WindowWidthTier.Narrow;
        vm.IsRailOverlayOpen = true;

        vm.WidthTier = WindowWidthTier.Compact;

        Assert.False(vm.IsRailOverlayOpen);
        Assert.False(vm.IsInspectorOverlayOpen);
    }

    [Fact]
    public void CloseOverlays_ReportsWhetherAnythingWasOpen()
    {
        var vm = NewVm();
        vm.WidthTier = WindowWidthTier.Narrow;
        Assert.False(vm.CloseOverlays());

        vm.IsInspectorOverlayOpen = true;
        Assert.True(vm.CloseOverlays());
        Assert.False(vm.IsInspectorOverlayOpen);
    }
}
