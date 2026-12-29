using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using InkTag.Gui.ViewModels;

namespace InkTag.Gui.Views;

public partial class TaggingWorkspaceView : UserControl
{
    public TaggingWorkspaceView()
    {
        InitializeComponent();
        // Tunnel so Enter/Space reach the workspace even when a button or list has focus.
        AddHandler(KeyDownEvent, OnWorkspaceKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnWorkspaceKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not TaggingWorkspaceViewModel vm || vm.IsFinished) return;
        // Never steal keys from text entry.
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;

        switch (e.Key)
        {
            case Key.Enter:
                if (vm.ApplyAndNextCommand.CanExecute(null)) vm.ApplyAndNextCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Space:
            case Key.Escape:
                vm.SkipCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private async void Candidate_PointerEntered(object? sender, PointerEventArgs e)
    {
        if ((sender as Control)?.DataContext is CandidateItemViewModel candidate)
        {
            await candidate.EnsureLargeCoverAsync();
        }
    }

    private void FillMissing_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TaggingWorkspaceViewModel vm) vm.MergeMode = WorkspaceMergeMode.FillMissing;
    }

    private void Overwrite_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TaggingWorkspaceViewModel vm) vm.MergeMode = WorkspaceMergeMode.Overwrite;
    }
}
