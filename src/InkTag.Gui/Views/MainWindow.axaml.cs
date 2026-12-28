using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using InkTag.Core;
using InkTag.Gui.ViewModels;

namespace InkTag.Gui.Views;

public partial class MainWindow : Window
{
    private const double MinInspectorWidth = 320;
    private const double DefaultInspectorWidth = 360;
    private GridLength _savedInspectorWidth = new GridLength(DefaultInspectorWidth);

    private const double MinRailWidth = 180;
    private const double DefaultRailWidth = 230;
    private GridLength _savedRailWidth = new GridLength(DefaultRailWidth);

    private ColumnDefinition? InspectorColumn => 
        MainWorkspaceGrid?.ColumnDefinitions != null && MainWorkspaceGrid.ColumnDefinitions.Count > 4 
            ? MainWorkspaceGrid.ColumnDefinitions[4] 
            : null;

    private ColumnDefinition? RailColumn =>
        MainWorkspaceGrid?.ColumnDefinitions != null && MainWorkspaceGrid.ColumnDefinitions.Count > 0 
            ? MainWorkspaceGrid.ColumnDefinitions[0] 
            : null;

    public MainWindow()
    {
        InitializeComponent();
        
        var vm = new MainWindowViewModel();
        DataContext = vm;

        vm.SaveFinishedWithErrors += OnSaveFinishedWithErrors;
        vm.RequestOpenBulkScrapeQueue += () => BulkScrapeQueue_Click(null, new RoutedEventArgs());
        vm.RequestOpenTaggingWorkspace += () => TaggingWorkspace_Click(null, new RoutedEventArgs());
        vm.RequestOpenRenameFiles += () => RenameFiles_Click(null, new RoutedEventArgs());
        vm.ConfirmCbrConversionRequested = async fileNames =>
        {
            var dialog = new CbrConversionConfirmWindow(fileNames);
            var result = await dialog.ShowDialog<bool>(this);
            return (result, dialog.DoNotAskAgain);
        };
        vm.ConfirmUnsavedChangesRequested = async action =>
        {
            var dialog = new PromptWindow($"You have unsaved changes. Would you like to save them before {action}?");
            await dialog.ShowDialog(this);
            return dialog.Result switch
            {
                PromptWindow.PromptResult.Save => UnsavedChangesChoice.Save,
                PromptWindow.PromptResult.Discard => UnsavedChangesChoice.Discard,
                _ => UnsavedChangesChoice.Cancel
            };
        };
        vm.PropertyChanged += Vm_PropertyChanged;
        vm.RequestSelectAll += () => ComicsGrid.SelectAll();

        ApplyLayout();

        if (DebugLoggingMenuCheckBox != null)
        {
            DebugLoggingMenuCheckBox.IsChecked = InkTag.Core.Logging.AppLogger.IsDebugEnabled;
        }
    }

    private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.IsInspectorVisible):
            case nameof(MainWindowViewModel.IsRailVisible):
            case nameof(MainWindowViewModel.WidthTier):
                ApplyLayout();
                break;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty && DataContext is MainWindowViewModel vm)
        {
            vm.WidthTier = WindowWidthTiers.FromWidth(Bounds.Width);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is MainWindowViewModel vm && vm.CloseOverlays())
        {
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    private const double OverlayInspectorWidth = 340;

    /// <summary>
    /// Applies the responsive layout for the current width tier: inline panes (Full / Compact) or
    /// overlay panes (Narrow), plus the one- or two-row filter bar.
    /// </summary>
    private void ApplyLayout()
    {
        if (DataContext is not MainWindowViewModel vm || MainWorkspaceGrid == null ||
            RailPane == null || InspectorPane == null || CenterPane == null)
        {
            return;
        }

        var columns = MainWorkspaceGrid.ColumnDefinitions;

        if (vm.IsNarrowTier)
        {
            // Remember inline widths, then collapse every side column; panes float over the grid.
            UpdateRailColumnWidth(false);
            UpdateInspectorColumnWidth(false);
            columns[2].MinWidth = 0;

            Grid.SetColumn(CenterPane, 0);
            Grid.SetColumnSpan(CenterPane, 5);

            Grid.SetColumn(RailPane, 0);
            Grid.SetColumnSpan(RailPane, 5);
            RailPane.HorizontalAlignment = HorizontalAlignment.Left;
            RailPane.Width = DefaultRailWidth;
            RailPane.ZIndex = 20;
            RailPane.BoxShadow = BoxShadows.Parse("4 0 16 0 #80000000");

            Grid.SetColumn(InspectorPane, 0);
            Grid.SetColumnSpan(InspectorPane, 5);
            InspectorPane.HorizontalAlignment = HorizontalAlignment.Right;
            InspectorPane.MinWidth = 0;
            InspectorPane.Width = OverlayInspectorWidth;
            InspectorPane.ZIndex = 20;
            InspectorPane.BoxShadow = BoxShadows.Parse("-4 0 16 0 #80000000");
        }
        else
        {
            Grid.SetColumn(CenterPane, 2);
            Grid.SetColumnSpan(CenterPane, 1);
            columns[2].MinWidth = 400;

            Grid.SetColumn(RailPane, 0);
            Grid.SetColumnSpan(RailPane, 1);
            RailPane.HorizontalAlignment = HorizontalAlignment.Stretch;
            RailPane.Width = double.NaN;
            RailPane.ZIndex = 0;
            RailPane.BoxShadow = default;

            Grid.SetColumn(InspectorPane, 4);
            Grid.SetColumnSpan(InspectorPane, 1);
            InspectorPane.HorizontalAlignment = HorizontalAlignment.Stretch;
            InspectorPane.Width = double.NaN;
            InspectorPane.MinWidth = MinInspectorWidth;
            InspectorPane.ZIndex = 0;
            InspectorPane.BoxShadow = default;

            UpdateRailColumnWidth(vm.IsRailVisible);
            UpdateInspectorColumnWidth(vm.IsInspectorVisible);

            if (vm.IsInspectorVisible && InspectorColumn != null)
            {
                // Compact tier keeps the inspector at its minimum so the grid gets the room.
                double max = vm.IsFullTier ? 750 : MinInspectorWidth;
                InspectorColumn.MaxWidth = max;
                if (InspectorColumn.Width.IsAbsolute && InspectorColumn.Width.Value > max)
                {
                    InspectorColumn.Width = new GridLength(max);
                }
            }
        }

        ApplyFilterBarLayout(vm.IsFullTier);
    }

    private void ApplyFilterBarLayout(bool singleRow)
    {
        if (FilterSearchBox == null || FilterStatusLabel == null) return;

        if (singleRow)
        {
            Grid.SetRow(FilterSearchBox, 0);
            Grid.SetColumn(FilterSearchBox, 1);
            Grid.SetColumnSpan(FilterSearchBox, 1);
            FilterSearchBox.Margin = new Thickness(16, 0);
        }
        else
        {
            Grid.SetRow(FilterSearchBox, 1);
            Grid.SetColumn(FilterSearchBox, 0);
            Grid.SetColumnSpan(FilterSearchBox, 3);
            FilterSearchBox.Margin = new Thickness(0, 6, 0, 0);
        }
    }

    private void UpdateRailColumnWidth(bool isVisible)
    {
        if (RailColumn == null) return;

        if (!isVisible)
        {
            if (RailColumn.Width.Value >= MinRailWidth)
            {
                _savedRailWidth = RailColumn.Width;
            }
            RailColumn.MinWidth = 0;
            RailColumn.Width = new GridLength(0);
        }
        else
        {
            RailColumn.MinWidth = MinRailWidth;
            RailColumn.MaxWidth = 350;
            RailColumn.Width = _savedRailWidth.Value >= MinRailWidth ? _savedRailWidth : new GridLength(DefaultRailWidth);
        }
    }

    private void UpdateInspectorColumnWidth(bool isVisible)
    {
        if (InspectorColumn == null) return;

        if (!isVisible)
        {
            if (InspectorColumn.Width.Value >= MinInspectorWidth)
            {
                _savedInspectorWidth = InspectorColumn.Width;
            }
            InspectorColumn.MinWidth = 0;
            InspectorColumn.Width = new GridLength(0);
        }
        else
        {
            InspectorColumn.MinWidth = MinInspectorWidth;
            InspectorColumn.MaxWidth = 750;
            InspectorColumn.Width = _savedInspectorWidth.Value >= MinInspectorWidth ? _savedInspectorWidth : new GridLength(DefaultInspectorWidth);
        }
    }

    private async void OnSaveFinishedWithErrors()
    {
        if (DataContext is MainWindowViewModel vm && vm.SaveFailures.Any())
        {
            var dialog = new ErrorSummaryWindow(vm.SaveFailures);
            await dialog.ShowDialog(this);
        }
    }

    private async void OpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Comics Folder",
            AllowMultiple = false
        });

        if (folders != null && folders.Count > 0)
        {
            var folderPath = folders[0].Path.LocalPath;
            if (DataContext is MainWindowViewModel vm)
            {
                if (!await vm.ConfirmCanReloadAsync("opening another folder")) return;
                vm.SelectedDirectory = folderPath;
                await vm.LoadDirectoryCommand.ExecuteAsync(null);
            }
        }
    }

    private async void ExportCsv_Click(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export CSV File",
            DefaultExtension = ".csv",
            SuggestedFileName = "comics_metadata.csv"
        });

        if (file != null)
        {
            var filePath = file.Path.LocalPath;
            if (DataContext is MainWindowViewModel vm)
            {
                await vm.ExportCsvCommand.ExecuteAsync(filePath);
            }
        }
    }

    private void SelectAll_Click(object? sender, RoutedEventArgs e)
    {
        ComicsGrid.SelectAll();
    }

    private void ClearSelection_Click(object? sender, RoutedEventArgs e)
    {
        ComicsGrid.SelectedItems.Clear();
    }

    private async void Settings_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow();
        await dialog.ShowDialog(this);
        if (DataContext is MainWindowViewModel vm)
        {
            vm.RefreshThemeFromSettings();
        }
    }

    private async void ScrapeMetadata_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            if (!vm.CanAutoTagSingle)
            {
                return;
            }

            var targetItem = vm.ActiveComic ?? vm.Comics.FirstOrDefault();
            if (targetItem == null)
            {
                return;
            }

            if (!await ApiKeyRequiredWindow.EnsureApiKeyConfiguredAsync(this))
            {
                return;
            }

            if (vm.ActiveComic == null)
            {
                vm.ActiveComic = targetItem;
            }

            if (targetItem.CoverImage == null && !string.IsNullOrEmpty(targetItem.FilePath))
            {
                await targetItem.LoadCoverAsync(Services.SharedImageResources.ArchiveCoverService, System.Threading.CancellationToken.None);
            }

            var model = targetItem.ToModel();
            var dialog = new ScraperMatchWindow(model, null, targetItem.CoverImage, targetItem.CoverHash != 0 ? targetItem.CoverHash : null, targetItem.FilePath);
            await dialog.ShowDialog(this);

            if (dialog.WasApplied)
            {
                targetItem.LoadFromModel(model);
                targetItem.LastMatchConfidence = dialog.SelectedCandidate?.VisualSimilarity ?? dialog.SelectedCandidate?.MatchConfidence;
                targetItem.IsDirty = true;
            }
        }
    }

    private async void SeriesSearchWizard_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            if (!vm.CanAutoTagSingle)
            {
                return;
            }

            var targetItem = vm.ActiveComic ?? vm.Comics.FirstOrDefault();
            if (targetItem == null)
            {
                return;
            }

            if (!await ApiKeyRequiredWindow.EnsureApiKeyConfiguredAsync(this))
            {
                return;
            }

            if (vm.ActiveComic == null)
            {
                vm.ActiveComic = targetItem;
            }

            if (targetItem.CoverImage == null && !string.IsNullOrEmpty(targetItem.FilePath))
            {
                await targetItem.LoadCoverAsync(Services.SharedImageResources.ArchiveCoverService, System.Threading.CancellationToken.None);
            }

            string initialQuery = targetItem.Series ?? "";
            var wizard = new SeriesSearchWizardWindow(initialQuery, targetItem.CoverHash != 0 ? targetItem.CoverHash : null, targetItem.FilePath);
            await wizard.ShowDialog(this);

            if (wizard.WasApplied && wizard.SelectedResult != null)
            {
                var model = targetItem.ToModel();

                // Re-score the wizard result against this comic's own query: candidates fetched
                // in the wizard are scored series-only (~50 %) until re-scored per target comic.
                var rescoringQuery = new InkTag.Core.Scrapers.ComicSearchQuery
                {
                    Series = model.Series,
                    IssueNumber = model.Number,
                    Year = model.Year
                };
                wizard.SelectedResult.MatchConfidence = InkTag.Core.Scrapers.ComicVineProvider.CalculateConfidence(
                    wizard.SelectedResult, rescoringQuery, targetItem.CoverHash != 0 ? targetItem.CoverHash : null);

                if (wizard.RequestCompareDiff)
                {
                    var matchWindow = new ScraperMatchWindow(model, new[] { wizard.SelectedResult }, targetItem.CoverImage, targetItem.CoverHash != 0 ? targetItem.CoverHash : null, targetItem.FilePath);
                    await matchWindow.ShowDialog(this);
                    if (matchWindow.WasApplied)
                    {
                        targetItem.LoadFromModel(model);
                        targetItem.LastMatchConfidence = (matchWindow.SelectedCandidate?.VisualSimilarity ?? matchWindow.SelectedCandidate?.MatchConfidence)
                            ?? (wizard.SelectedResult.VisualSimilarity ?? wizard.SelectedResult.MatchConfidence);
                        targetItem.IsDirty = true;
                    }
                }
                else
                {
                    var scraperService = new InkTag.Core.Scrapers.MetadataScraperService(new InkTag.Core.Configuration.AppSettingsService());
                    var fetchedComic = await scraperService.FetchMetadataAsync(wizard.SelectedResult.IssueId);
                    scraperService.ApplyMetadata(model, fetchedComic, InkTag.Core.Scrapers.ScrapeMergeMode.OverwriteAll);
                    targetItem.LoadFromModel(model);
                    targetItem.LastMatchConfidence = wizard.SelectedResult.VisualSimilarity ?? wizard.SelectedResult.MatchConfidence;
                    targetItem.IsDirty = true;
                }
            }
        }
    }

    private void NativeTaggingWorkspace_Click(object? sender, EventArgs e) => TaggingWorkspace_Click(sender, new RoutedEventArgs());

    private async void TaggingWorkspace_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (!await ApiKeyRequiredWindow.EnsureApiKeyConfiguredAsync(this))
        {
            return;
        }

        // Review the grid selection when there is one, otherwise everything untagged.
        var queue = ComicsGrid.SelectedItems?.Cast<ComicItemViewModel>().Where(c => !c.HasReadError).ToList();
        if (queue == null || queue.Count == 0)
        {
            queue = vm.GetUntaggedReviewQueue();
        }

        if (queue.Count == 0)
        {
            vm.FilterStatusText = "Nothing to review: no untagged comics and no selection.";
            return;
        }

        await vm.OpenTaggingWorkspaceAsync(queue);
    }

    private async void BulkScrapeQueue_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            // Tag from saved data: the queue writes to the files and the grid is reloaded afterwards
            if (!await vm.ConfirmCanReloadAsync("starting Bulk Auto-Tag")) return;

            if (!await ApiKeyRequiredWindow.EnsureApiKeyConfiguredAsync(this))
            {
                return;
            }

            var targetComics = ComicsGrid.SelectedItems?.Cast<ComicItemViewModel>().ToList();
            if (targetComics == null || targetComics.Count == 0)
            {
                targetComics = vm.DisplayedComics.ToList();
            }

            var filePaths = targetComics
                .Where(c => !string.IsNullOrEmpty(c.FilePath))
                .Select(c => c.FilePath)
                .ToList();

            if (filePaths.Count == 0)
            {
                // If no comics are loaded in the grid, prompt the user to select a folder
                var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
                if (storage != null)
                {
                    var folders = await storage.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
                    {
                        Title = "Select Comic Folder to Bulk Scrape",
                        AllowMultiple = false
                    });

                    if (folders.Count > 0)
                    {
                        string folderPath = folders[0].Path.LocalPath;
                        filePaths = Directory.GetFiles(folderPath, "*.*", SearchOption.AllDirectories)
                            .Where(MetadataEditor.IsSupportedComicFile)
                            .ToList();
                    }
                }
            }

            if (filePaths.Count == 0)
            {
                return;
            }

            var queueWindow = new BulkScrapeQueueWindow(filePaths);
            await queueWindow.ShowDialog(this);

            if (queueWindow.WasApplied)
            {
                // Reload comic metadata in the main grid
                if (!string.IsNullOrEmpty(vm.SelectedDirectory) && Directory.Exists(vm.SelectedDirectory))
                {
                    await vm.LoadDirectoryCommand.ExecuteAsync(null);
                }
                else
                {
                    var editor = new MetadataEditor();
                    foreach (var comic in vm.Comics)
                    {
                        string checkPath = comic.FilePath;
                        if (comic.IsCbr && !File.Exists(checkPath))
                        {
                            string cbzPath = Path.ChangeExtension(checkPath, ".cbz");
                            if (File.Exists(cbzPath))
                            {
                                comic.UpdateFilePath(cbzPath);
                                checkPath = cbzPath;
                            }
                        }

                        if (File.Exists(checkPath))
                        {
                            try
                            {
                                var read = editor.ReadMetadata(checkPath);
                                comic.LoadFromModel(read);
                                comic.HasEmbeddedXml = true;
                                comic.IsDirty = false;
                            }
                            catch { }
                        }
                    }
                    vm.UpdateCounts();
                    vm.ApplyFilter();
                }

                if (queueWindow.AppliedMatchConfidences.Count > 0)
                {
                    foreach (var comic in vm.Comics)
                    {
                        if (queueWindow.AppliedMatchConfidences.TryGetValue(comic.FilePath, out double conf))
                        {
                            comic.LastMatchConfidence = conf;
                        }
                    }
                }
            }
        }
    }

    private void InferMetadataFromFilenames_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            var targetComics = ComicsGrid.SelectedItems?.Cast<ComicItemViewModel>().ToList();
            if (targetComics == null || targetComics.Count == 0)
            {
                targetComics = vm.DisplayedComics.ToList();
            }

            foreach (var item in targetComics)
            {
                if (string.IsNullOrEmpty(item.FilePath)) continue;

                var parsed = InkTag.Core.Parsing.ComicFilenameParser.Parse(item.FilePath);
                bool modified = false;

                if (string.IsNullOrWhiteSpace(item.Series) && !string.IsNullOrWhiteSpace(parsed.Series))
                {
                    item.Series = parsed.Series;
                    modified = true;
                }

                if (string.IsNullOrWhiteSpace(item.Number) && !string.IsNullOrWhiteSpace(parsed.IssueNumber))
                {
                    item.Number = parsed.IssueNumber;
                    modified = true;
                }

                if ((!item.Year.HasValue || item.Year == 0) && parsed.Year.HasValue)
                {
                    item.Year = parsed.Year.Value;
                    modified = true;
                }

                if ((!item.Volume.HasValue || item.Volume == 0) && parsed.Volume.HasValue)
                {
                    item.Volume = parsed.Volume.Value;
                    modified = true;
                }

                if (modified)
                {
                    item.IsDirty = true;
                }
            }
        }
    }

    private async void RenameFiles_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            var targetComics = ComicsGrid.SelectedItems?.Cast<ComicItemViewModel>().ToList();
            if (targetComics == null || targetComics.Count == 0)
            {
                targetComics = vm.DisplayedComics.ToList();
            }

            if (targetComics.Count == 0)
            {
                return;
            }

            var items = targetComics.Select(c => (c.FilePath, c.ToModel())).ToList();
            var renameDialog = new RenamePreviewWindow(items);
            await renameDialog.ShowDialog(this);

            if (renameDialog.WasApplied && renameDialog.Result != null)
            {
                int renamedCount = 0;
                foreach (var res in renameDialog.Result.Items)
                {
                    if (res.HasChange && string.IsNullOrEmpty(res.ErrorMessage) && !string.IsNullOrEmpty(res.ProposedFilePath))
                    {
                        var matchingComic = vm.Comics.FirstOrDefault(c => string.Equals(c.FilePath, res.OriginalFilePath, StringComparison.OrdinalIgnoreCase));
                        if (matchingComic != null)
                        {
                            matchingComic.FilePath = res.ProposedFilePath;
                            matchingComic.FileName = res.ProposedFilename;
                            renamedCount++;
                        }
                    }
                }

                if (renamedCount > 0)
                {
                    vm.UpdateStatusText = $"Successfully renamed {renamedCount} file(s).";
                }
            }
        }
    }

    private void NativeInferMetadataFromFilenames_Click(object? sender, EventArgs e) => InferMetadataFromFilenames_Click(sender, new RoutedEventArgs());

    private void NativeSeriesSearchWizard_Click(object? sender, EventArgs e) => SeriesSearchWizard_Click(sender, new RoutedEventArgs());

    private async void OpenAbout_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new AboutWindow();
            await dialog.ShowDialog(this);
        }
        catch (Exception ex)
        {
            InkTag.Core.Logging.AppLogger.LogError("Failed to open About window.", ex);
        }
    }

    private void Exit_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void NativeOpenFolder_Click(object? sender, EventArgs e) => OpenFolder_Click(sender, new RoutedEventArgs());
    private async void NativeSaveAll_Click(object? sender, EventArgs e)
    {
        try
        {
            Focus();
            if (DataContext is MainWindowViewModel vm) await vm.SaveAllCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            InkTag.Core.Logging.AppLogger.LogError("Failed to save all from native menu.", ex);
        }
    }
    private void NativeExportCsv_Click(object? sender, EventArgs e) => ExportCsv_Click(sender, new RoutedEventArgs());
    private void NativeExit_Click(object? sender, EventArgs e) => Close();
    private void NativeSelectAll_Click(object? sender, EventArgs e) => SelectAll_Click(sender, new RoutedEventArgs());
    private void NativeClearSelection_Click(object? sender, EventArgs e) => ClearSelection_Click(sender, new RoutedEventArgs());
    private async void NativeRefreshGrid_Click(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) await vm.RefreshGridCommand.ExecuteAsync(null);
    }
    private void NativeOpenLogs_Click(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.OpenLogsCommand.Execute(null);
    }
    private async void NativeCheckForUpdates_Click(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) await vm.CheckForUpdatesCommand.ExecuteAsync(null);
    }
    private void NativeAbout_Click(object? sender, EventArgs e) => OpenAbout_Click(sender, new RoutedEventArgs());
    private void NativeSettings_Click(object? sender, EventArgs e) => Settings_Click(sender, new RoutedEventArgs());
    private void NativeScrapeMetadata_Click(object? sender, EventArgs e) => ScrapeMetadata_Click(sender, new RoutedEventArgs());
    private void NativeBulkScrapeQueue_Click(object? sender, EventArgs e) => BulkScrapeQueue_Click(sender, new RoutedEventArgs());
    private void NativeRenameFiles_Click(object? sender, EventArgs e) => RenameFiles_Click(sender, new RoutedEventArgs());
    private async void NativeSyncToKomga_Click(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) await vm.SyncToKomgaCommand.ExecuteAsync(null);
    }
    private void NativeShowOverview_Click(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.ShowOverviewViewCommand.Execute(null);
    }
    private void NativeShowSpreadsheet_Click(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.ShowSpreadsheetViewCommand.Execute(null);
    }
    private void NativeShowCoverWall_Click(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.ShowCoverWallViewCommand.Execute(null);
    }

    private void CoverCard_PointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm &&
            sender is Avalonia.Controls.Control { DataContext: ComicItemViewModel comic })
        {
            vm.SelectCoverCard(comic);
        }
    }

    private void CoverCardAutoTag_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm &&
            sender is Avalonia.Controls.Control { DataContext: ComicItemViewModel comic })
        {
            vm.ActiveComic = comic;
            ScrapeMetadata_Click(sender, e);
        }
    }

    private void CoverWallScrollViewer_SizeChanged(object? sender, Avalonia.Controls.SizeChangedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.UpdateCoverWallViewportWidth(Math.Max(120, e.NewSize.Width - 24));
        }
    }

    private void CoverWallItemsControl_ContainerPrepared(object? sender, Avalonia.Controls.ContainerPreparedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm &&
            e.Container.DataContext is IReadOnlyList<ComicItemViewModel> row)
        {
            vm.RequestCoverWallRowThumbnails(row);
        }
    }

    private void CoverWallItemsControl_ContainerClearing(object? sender, Avalonia.Controls.ContainerClearingEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm &&
            e.Container.DataContext is IReadOnlyList<ComicItemViewModel> row)
        {
            vm.CancelCoverWallRowThumbnails(row);
        }
    }
    private void NativeToggleDebugLogging_Click(object? sender, EventArgs e) => ToggleDebugLogging_Click(sender, new RoutedEventArgs());
    private void NativeThemeSystem_Click(object? sender, EventArgs e) => ThemeSystem_Click(sender, new RoutedEventArgs());
    private void NativeThemeDark_Click(object? sender, EventArgs e) => ThemeDark_Click(sender, new RoutedEventArgs());
    private void NativeThemeLight_Click(object? sender, EventArgs e) => ThemeLight_Click(sender, new RoutedEventArgs());

    private void ThemeSystem_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SetTheme(InkTag.Core.Configuration.AppThemeMode.System);
        }
    }

    private void ThemeDark_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SetTheme(InkTag.Core.Configuration.AppThemeMode.Dark);
        }
    }

    private void ThemeLight_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SetTheme(InkTag.Core.Configuration.AppThemeMode.Light);
        }
    }

    private void ToggleDebugLogging_Click(object? sender, RoutedEventArgs e)
    {
        var settingsService = new InkTag.Core.Configuration.AppSettingsService();
        var settings = settingsService.Settings;
        bool newState = !InkTag.Core.Logging.AppLogger.IsDebugEnabled;
        settings.EnableDebugLogging = newState;
        settingsService.SaveSettings(settings);
        InkTag.Core.Logging.AppLogger.IsDebugEnabled = newState;

        if (DebugLoggingMenuCheckBox != null)
        {
            DebugLoggingMenuCheckBox.IsChecked = newState;
        }

        InkTag.Core.Logging.AppLogger.LogInfo($"Verbose / Debug logging toggled {(newState ? "ON" : "OFF")} by user.");
    }

    private void DataGrid_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is DataGrid grid && DataContext is MainWindowViewModel vm)
        {
            vm.UpdateSelection(grid.SelectedItems);
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.HasDirtyItems)
        {
            e.Cancel = true;

            var dialog = new PromptWindow();
            await dialog.ShowDialog(this);

            if (dialog.Result == PromptWindow.PromptResult.Save)
            {
                await vm.SaveAllCommand.ExecuteAsync(null);
                // SaveAll marks rows clean via dispatcher posts: let those run before checking
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
                if (vm.CanCloseAfterSave)
                {
                    Close();
                }
                else
                {
                    vm.ProgressText = $"Still open: {vm.Comics.Count(c => c.IsDirty)} comic(s) have unsaved changes.";
                }
            }
            else if (dialog.Result == PromptWindow.PromptResult.Discard)
            {
                foreach (var item in vm.Comics)
                {
                    item.IsDirty = false;
                }
                Close();
            }
        }
        else
        {
            base.OnClosing(e);
        }
    }
}
