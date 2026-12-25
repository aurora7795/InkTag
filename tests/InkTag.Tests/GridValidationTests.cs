using InkTag.Core;
using InkTag.Gui.ViewModels;
using Xunit;

namespace InkTag.Tests;

public class GridValidationTests
{
    private static ComicItemViewModel Create() =>
        new("/tmp/test.cbz", new ComicInfo { Series = "Batman", Year = 2020, Month = 5, Day = 10 });

    [Theory]
    [InlineData(nameof(ComicItemViewModel.Year), 99)]
    [InlineData(nameof(ComicItemViewModel.Month), 13)]
    [InlineData(nameof(ComicItemViewModel.Day), 32)]
    [InlineData(nameof(ComicItemViewModel.Volume), -1)]
    public void InvalidGridValue_SetsHasErrors_AndCorrectionClearsIt(string property, int invalid)
    {
        var vm = Create();
        Assert.False(vm.HasErrors);
        var prop = typeof(ComicItemViewModel).GetProperty(property)!;

        prop.SetValue(vm, invalid);
        Assert.True(vm.HasErrors);

        prop.SetValue(vm, 1000 > invalid && property != nameof(ComicItemViewModel.Year) ? 1 : 2020);
        Assert.False(vm.HasErrors);
    }

    [Fact]
    public void ClearingAnInvalidValue_ClearsError()
    {
        var vm = Create();
        vm.Month = 13;
        Assert.True(vm.HasErrors);
        vm.Month = null;
        Assert.False(vm.HasErrors);
    }

    [Fact]
    public void InvalidValue_BlocksCanSave_AndRaisesCanSaveChange()
    {
        using var main = new MainWindowViewModel();
        var vm = Create();
        main.Comics.Add(vm);
        vm.IsDirty = true;
        Assert.True(main.CanSave);

        var changed = new List<string?>();
        main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.Year = 99;

        Assert.Contains(nameof(MainWindowViewModel.CanSave), changed);
        Assert.False(main.CanSave);

        vm.Year = 1999;
        Assert.True(main.CanSave);
    }

    [Fact]
    public async Task SaveAll_SkipsRowsWithValidationErrors()
    {
        using var main = new MainWindowViewModel();
        var vm = Create();
        main.Comics.Add(vm);
        vm.Month = 13;

        await main.SaveAllCommand.ExecuteAsync(null);

        Assert.True(vm.IsDirty);
        Assert.True(vm.HasErrors);
    }
}
