using System;
using System.IO;
using System.Threading.Tasks;
using InkTag.Core;
using InkTag.Gui.ViewModels;
using Xunit;

namespace InkTag.Tests;

[Collection("ProcessStateTests")]
public class UnsavedEditsOnReloadTests
{
    private static ComicItemViewModel DirtyComic() =>
        new("/tmp/unsaved-reload.cbz", new ComicInfo { Series = "Batman" }) { IsDirty = true };

    [Fact]
    public async Task ConfirmCanReload_WithNothingUnsaved_DoesNotPrompt()
    {
        using var vm = new MainWindowViewModel();
        vm.Comics.Add(new ComicItemViewModel("/tmp/clean.cbz", new ComicInfo { Series = "Batman" }));
        bool prompted = false;
        vm.ConfirmUnsavedChangesRequested = _ => { prompted = true; return Task.FromResult(UnsavedChangesChoice.Cancel); };

        Assert.True(await vm.ConfirmCanReloadAsync("refreshing the grid"));
        Assert.False(prompted);
    }

    [Fact]
    public async Task ConfirmCanReload_Cancel_KeepsEditsAndAborts()
    {
        using var vm = new MainWindowViewModel();
        vm.Comics.Add(DirtyComic());
        string? action = null;
        vm.ConfirmUnsavedChangesRequested = a => { action = a; return Task.FromResult(UnsavedChangesChoice.Cancel); };

        Assert.False(await vm.ConfirmCanReloadAsync("refreshing the grid"));
        Assert.Equal("refreshing the grid", action);
        Assert.True(vm.HasDirtyItems);
    }

    [Fact]
    public async Task ConfirmCanReload_WithoutHandler_NeverDiscardsSilently()
    {
        using var vm = new MainWindowViewModel();
        vm.Comics.Add(DirtyComic());

        Assert.False(await vm.ConfirmCanReloadAsync("refreshing the grid"));
        Assert.True(vm.HasDirtyItems);
    }

    [Fact]
    public async Task ConfirmCanReload_Discard_ClearsDirtyFlagsAndProceeds()
    {
        using var vm = new MainWindowViewModel();
        vm.Comics.Add(DirtyComic());
        vm.ConfirmUnsavedChangesRequested = _ => Task.FromResult(UnsavedChangesChoice.Discard);

        Assert.True(await vm.ConfirmCanReloadAsync("opening another folder"));
        Assert.False(vm.HasDirtyItems);
    }

    [Fact]
    public async Task RefreshGrid_WithUnsavedEdits_CancelLeavesGridUntouched()
    {
        string dir = Path.Combine(Path.GetTempPath(), "inktag-reload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var vm = new MainWindowViewModel();
            vm.SelectedDirectory = dir;
            var comic = DirtyComic();
            vm.Comics.Add(comic);
            vm.ConfirmUnsavedChangesRequested = _ => Task.FromResult(UnsavedChangesChoice.Cancel);

            await vm.RefreshGridCommand.ExecuteAsync(null);

            Assert.Single(vm.Comics);
            Assert.Same(comic, vm.Comics[0]);
            Assert.True(comic.IsDirty);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task RefreshGrid_WithUnsavedEdits_DiscardReloadsFromDisk()
    {
        string dir = Path.Combine(Path.GetTempPath(), "inktag-reload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var vm = new MainWindowViewModel();
            vm.SelectedDirectory = dir;
            vm.Comics.Add(DirtyComic());
            vm.ConfirmUnsavedChangesRequested = _ => Task.FromResult(UnsavedChangesChoice.Discard);

            await vm.RefreshGridCommand.ExecuteAsync(null);

            Assert.Empty(vm.Comics);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
