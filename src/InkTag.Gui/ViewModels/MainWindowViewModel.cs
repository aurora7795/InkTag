using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using InkTag.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InkTag.Gui.Services;
using InkTag.Core.Logging;

namespace InkTag.Gui.ViewModels;

public enum ComicFilterMode
{
    All,
    Untagged,
    Modified,
    Errors
}

public enum MainWindowViewMode
{
    Overview,
    Spreadsheet,
    CoverWall,
    TaggingWorkspace
}

public enum CoverWallSortMode
{
    Default,
    Series,
    IssueNumber,
    Publisher,
    UntaggedFirst
}

/// <summary>User decision when an action would discard unsaved grid edits.</summary>
public enum UnsavedChangesChoice { Save, Discard, Cancel }

public partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly ComicScannerService _scannerService = new();
    private readonly ArchiveCoverService _coverService = new();
    private readonly InkTag.Core.Configuration.AppSettingsService _settingsService;
    private readonly List<ComicItemViewModel> _selectedComics = new();
    private bool _isInitializingLayoutState;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _coverLoadCts;
    private CancellationTokenSource? _coverWallCts;
    private CancellationTokenSource? _saveCts;
    private Velopack.UpdateInfo? _pendingUpdateInfo;
    private string? _pendingReleaseUrl;

    [ObservableProperty]
    private string _appVersionText = $"InkTag Desktop v{UpdateService.CurrentAppVersion.ToString(3)}";

    [ObservableProperty]
    private string _updateStatusText = string.Empty;

    [ObservableProperty]
    private bool _isUpdateAvailable;

    [ObservableProperty]
    private string _selectedDirectory = string.Empty;

    public bool HasSelectedDirectory => !string.IsNullOrWhiteSpace(SelectedDirectory);

    public string SelectedDirectoryFolderName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(SelectedDirectory)) return "No library opened";
            try
            {
                var dir = new DirectoryInfo(SelectedDirectory);
                return string.IsNullOrEmpty(dir.Name) ? SelectedDirectory : dir.Name;
            }
            catch
            {
                return SelectedDirectory;
            }
        }
    }

    partial void OnSelectedDirectoryChanged(string value)
    {
        OnPropertyChanged(nameof(HasSelectedDirectory));
        OnPropertyChanged(nameof(SelectedDirectoryFolderName));
    }

    [ObservableProperty]
    private bool _isRecursive = true;

    [ObservableProperty]
    private bool _isInspectorVisible = true;

    [ObservableProperty]
    private bool _isRailVisible = true;

    // ---- Responsive layout tiers ----
    // IsRailVisible / IsInspectorVisible are the user's persisted preferences. In the Narrow tier the
    // panes become transient overlays driven by the two flags below, so resizing never overwrites them.
    [ObservableProperty]
    private WindowWidthTier _widthTier = WindowWidthTier.Full;

    [ObservableProperty]
    private bool _isRailOverlayOpen;

    [ObservableProperty]
    private bool _isInspectorOverlayOpen;

    public bool IsNarrowTier => WidthTier == WindowWidthTier.Narrow;
    public bool IsFullTier => WidthTier == WindowWidthTier.Full;
    public bool ShowToolbarLabels => WidthTier == WindowWidthTier.Full;
    public string RecursiveCheckBoxLabel => WidthTier == WindowWidthTier.Full ? "Scan Subfolders Recursively" : "Recursive";
    public bool EffectiveRailVisible => IsNarrowTier ? IsRailOverlayOpen : IsRailVisible;
    public bool EffectiveInspectorVisible => IsNarrowTier ? IsInspectorOverlayOpen : IsInspectorVisible;
    public bool ShowRailSplitter => !IsNarrowTier && IsRailVisible;
    public bool ShowInspectorSplitter => !IsNarrowTier && IsInspectorVisible;

    partial void OnWidthTierChanged(WindowWidthTier value)
    {
        if (value != WindowWidthTier.Narrow)
        {
            IsRailOverlayOpen = false;
            IsInspectorOverlayOpen = false;
        }
        RaiseLayoutTierChanged();
    }

    partial void OnIsRailOverlayOpenChanged(bool value) => RaiseLayoutTierChanged();
    partial void OnIsInspectorOverlayOpenChanged(bool value) => RaiseLayoutTierChanged();

    private void RaiseLayoutTierChanged()
    {
        OnPropertyChanged(nameof(IsNarrowTier));
        OnPropertyChanged(nameof(IsFullTier));
        OnPropertyChanged(nameof(ShowToolbarLabels));
        OnPropertyChanged(nameof(RecursiveCheckBoxLabel));
        OnPropertyChanged(nameof(EffectiveRailVisible));
        OnPropertyChanged(nameof(EffectiveInspectorVisible));
        OnPropertyChanged(nameof(ShowRailSplitter));
        OnPropertyChanged(nameof(ShowInspectorSplitter));
    }

    partial void OnIsInspectorVisibleChanged(bool value) => RaiseLayoutTierChanged();

    partial void OnIsRailVisibleChanged(bool value)
    {
        RaiseLayoutTierChanged();
        if (_isInitializingLayoutState) return;
        var settings = _settingsService.Settings;
        if (settings.IsRailVisible != value)
        {
            settings.IsRailVisible = value;
            _settingsService.SaveSettings(settings);
        }
    }

    [ObservableProperty]
    private MainWindowViewMode _activeViewMode = MainWindowViewMode.Overview;

    public bool IsOverviewView => ActiveViewMode == MainWindowViewMode.Overview;
    public bool IsSpreadsheetView => ActiveViewMode == MainWindowViewMode.Spreadsheet;
    public bool IsCoverWallView => ActiveViewMode == MainWindowViewMode.CoverWall;
    public bool IsWorkspaceView => IsSpreadsheetView || IsCoverWallView;
    public bool IsTaggingWorkspaceView => ActiveViewMode == MainWindowViewMode.TaggingWorkspace;

    partial void OnActiveViewModeChanged(MainWindowViewMode value)
    {
        OnPropertyChanged(nameof(IsOverviewView));
        OnPropertyChanged(nameof(IsSpreadsheetView));
        OnPropertyChanged(nameof(IsCoverWallView));
        OnPropertyChanged(nameof(IsWorkspaceView));
        OnPropertyChanged(nameof(IsTaggingWorkspaceView));

        if (!_isInitializingLayoutState)
        {
            var settings = _settingsService.Settings;
            // The review loop is transient: reopen into the grid rather than an empty workspace.
            string modeStr = (value == MainWindowViewMode.TaggingWorkspace ? MainWindowViewMode.Spreadsheet : value).ToString();
            if (!string.Equals(settings.LastActiveViewMode, modeStr, StringComparison.Ordinal))
            {
                settings.LastActiveViewMode = modeStr;
                _settingsService.SaveSettings(settings);
            }
        }

        if (value == MainWindowViewMode.CoverWall)
        {
            StartCoverWallThumbnailLoad();
        }
    }

    [RelayCommand]
    public void ShowOverviewView() => ActiveViewMode = MainWindowViewMode.Overview;

    [RelayCommand]
    public void ShowSpreadsheetView() => ActiveViewMode = MainWindowViewMode.Spreadsheet;

    [RelayCommand]
    public void ShowCoverWallView() => ActiveViewMode = MainWindowViewMode.CoverWall;

    [RelayCommand]
    public void ToggleRail()
    {
        if (IsNarrowTier)
        {
            bool open = !IsRailOverlayOpen;
            IsRailOverlayOpen = open;
            if (open) IsInspectorOverlayOpen = false;
        }
        else
        {
            IsRailVisible = !IsRailVisible;
        }
    }

    /// <summary>Closes any open Narrow-tier overlay. Returns true if something was closed.</summary>
    public bool CloseOverlays()
    {
        bool any = IsRailOverlayOpen || IsInspectorOverlayOpen;
        IsRailOverlayOpen = false;
        IsInspectorOverlayOpen = false;
        return any;
    }

    [RelayCommand]
    public void ToggleRecursive() => IsRecursive = !IsRecursive;

    [ObservableProperty]
    private double _coverCardWidth = 180.0;

    public double CoverCardHeight => Math.Round(CoverCardWidth * 1.45);

    private double _coverWallViewportWidth = 800.0;
    private int _coverWallColumns = 4;

    public int CoverWallColumns => _coverWallColumns;

    public ObservableCollection<IReadOnlyList<ComicItemViewModel>> CoverWallRows { get; } = new();

    public void UpdateCoverWallViewportWidth(double viewportWidth)
    {
        if (viewportWidth <= 0) return;
        _coverWallViewportWidth = viewportWidth;
        RecalculateCoverWallColumns();
    }

    private void RecalculateCoverWallColumns()
    {
        const double cardSpacing = 12.0;
        int newColumns = Math.Max(1, (int)Math.Floor((_coverWallViewportWidth + cardSpacing) / (CoverCardWidth + cardSpacing)));
        if (newColumns != _coverWallColumns)
        {
            _coverWallColumns = newColumns;
            OnPropertyChanged(nameof(CoverWallColumns));
            RebuildCoverWallRows();
        }
    }

    private void RebuildCoverWallRows()
    {
        CoverWallRows.Clear();
        if (DisplayedComics.Count == 0) return;

        int cols = Math.Max(1, _coverWallColumns);
        for (int i = 0; i < DisplayedComics.Count; i += cols)
        {
            int count = Math.Min(cols, DisplayedComics.Count - i);
            var row = new List<ComicItemViewModel>(count);
            for (int j = 0; j < count; j++)
            {
                row.Add(DisplayedComics[i + j]);
            }
            CoverWallRows.Add(row);
        }
    }

    partial void OnCoverCardWidthChanged(double value)
    {
        OnPropertyChanged(nameof(CoverCardHeight));
        RecalculateCoverWallColumns();
    }

    [ObservableProperty]
    private CoverWallSortMode _coverWallSortMode = CoverWallSortMode.Default;

    public IReadOnlyList<CoverWallSortMode> CoverWallSortModes { get; } = Enum.GetValues<CoverWallSortMode>();

    partial void OnCoverWallSortModeChanged(CoverWallSortMode value)
    {
        ApplyFilter();
    }

    [RelayCommand]
    public void SelectCoverCard(ComicItemViewModel? comic)
    {
        if (comic == null) return;
        ActiveComic = comic;
    }

    [RelayCommand]
    public void InspectCoverCard(ComicItemViewModel? comic)
    {
        if (comic == null) return;
        ActiveComic = comic;
        IsInspectorVisible = true;
        if (IsNarrowTier) IsInspectorOverlayOpen = true;
    }

    [RelayCommand]
    public void OpenCoverCard(ComicItemViewModel? comic)
    {
        if (comic == null || string.IsNullOrEmpty(comic.FilePath) || !File.Exists(comic.FilePath)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = comic.FilePath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppLogger.LogError($"[MainWindowViewModel] Failed to open '{comic.FilePath}': {ex.Message}");
            FilterStatusText = $"Failed to open file: {ex.Message}";
        }
    }

    [ObservableProperty]
    private InkTag.Core.Configuration.AppThemeMode _currentThemeMode = InkTag.Core.Configuration.AppThemeMode.System;

    public bool IsThemeSystem => CurrentThemeMode == InkTag.Core.Configuration.AppThemeMode.System;
    public bool IsThemeDark => CurrentThemeMode == InkTag.Core.Configuration.AppThemeMode.Dark;
    public bool IsThemeLight => CurrentThemeMode == InkTag.Core.Configuration.AppThemeMode.Light;

    public void SetTheme(InkTag.Core.Configuration.AppThemeMode mode)
    {
        CurrentThemeMode = mode;
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsThemeDark));
        OnPropertyChanged(nameof(IsThemeLight));

        App.ApplyTheme(mode);

        var settingsService = new InkTag.Core.Configuration.AppSettingsService();
        var settings = settingsService.Settings;
        if (settings.ThemeMode != mode)
        {
            settings.ThemeMode = mode;
            settingsService.SaveSettings(settings);
        }
    }

    public void RefreshThemeFromSettings()
    {
        var settingsService = new InkTag.Core.Configuration.AppSettingsService();
        CurrentThemeMode = settingsService.Settings.ThemeMode;
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsThemeDark));
        OnPropertyChanged(nameof(IsThemeLight));
    }

    [ObservableProperty]
    private ObservableCollection<ComicItemViewModel> _comics = new();

    public ObservableCollection<ComicItemViewModel> DisplayedComics { get; } = new();

    [ObservableProperty]
    private ComicFilterMode _filterMode = ComicFilterMode.All;

    [ObservableProperty]
    private string _filterSearchText = string.Empty;

    [ObservableProperty]
    private string _filterStatusText = "Ready";

    [ObservableProperty]
    private int _taggedCount;

    [ObservableProperty]
    private int _untaggedCount;

    [ObservableProperty]
    private int _modifiedCount;

    [ObservableProperty]
    private int _readErrorCount;

    [ObservableProperty]
    private int _taggedPercentage;

    public string AllFilterLabel => $"All ({Comics.Count})";
    public string UntaggedFilterLabel => $"Untagged ({UntaggedCount})";
    public string ModifiedFilterLabel => $"Modified ({ModifiedCount})";
    public string ErrorsFilterLabel => $"Errors ({ReadErrorCount})";

    public bool IsFilterAll
    {
        get => FilterMode == ComicFilterMode.All;
        set { if (value) FilterMode = ComicFilterMode.All; }
    }

    public bool IsFilterUntagged
    {
        get => FilterMode == ComicFilterMode.Untagged;
        set { if (value) FilterMode = ComicFilterMode.Untagged; }
    }

    public bool IsFilterModified
    {
        get => FilterMode == ComicFilterMode.Modified;
        set { if (value) FilterMode = ComicFilterMode.Modified; }
    }

    public bool IsFilterErrors
    {
        get => FilterMode == ComicFilterMode.Errors;
        set { if (value) FilterMode = ComicFilterMode.Errors; }
    }

    partial void OnFilterModeChanged(ComicFilterMode value)
    {
        OnPropertyChanged(nameof(IsFilterAll));
        OnPropertyChanged(nameof(IsFilterUntagged));
        OnPropertyChanged(nameof(IsFilterModified));
        OnPropertyChanged(nameof(IsFilterErrors));
        ApplyFilter();
    }

    partial void OnFilterSearchTextChanged(string value)
    {
        ApplyFilter();
    }

    private ComicItemViewModel? _activeComic;
    public ComicItemViewModel? ActiveComic
    {
        get => _activeComic;
        set
        {
            var previous = _activeComic;
            if (SetProperty(ref _activeComic, value))
            {
                if (previous != null) previous.IsActive = false;
                if (value != null) value.IsActive = true;
                if (value != null && IsNarrowTier)
                {
                    IsRailOverlayOpen = false;
                    IsInspectorOverlayOpen = true;
                }
                TriggerActiveComicCoverLoad();
                OnPropertyChanged(nameof(CanAutoTagSingle));
                OnPropertyChanged(nameof(AutoTagButtonTooltip));
            }
        }
    }

    [ObservableProperty]
    private bool _isLoading;

    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanAutoTagSingle));
        OnPropertyChanged(nameof(AutoTagButtonTooltip));
    }

    public int SelectedComicsCount => _selectedComics.Count;

    public bool CanAutoTagSingle
    {
        get
        {
            if (IsLoading) return false;
            if (_selectedComics.Count > 1) return false;
            if (_selectedComics.Count == 1) return true;
            return ActiveComic != null;
        }
    }

    public string AutoTagButtonTooltip
    {
        get
        {
            if (_selectedComics.Count > 1)
            {
                return $"Multiple items selected ({_selectedComics.Count}). Use 'Bulk Auto-Tag' for batch processing.";
            }
            if (ActiveComic != null || _selectedComics.Count == 1)
            {
                return "Auto-Tag metadata from ComicVine";
            }
            return "Select a comic to Auto-Tag metadata";
        }
    }

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private string _progressText = "Ready";

    // Dynamic Bulk Edit Rules
    public ObservableCollection<BulkEditRuleViewModel> BulkEditRules { get; } = new();

    // Legacy Bulk Edit Fields (maintained for compatibility)
    [ObservableProperty] private string? _bulkSeries;
    [ObservableProperty] private bool _bulkSeriesEnabled;
    [ObservableProperty] private string? _bulkPublisher;
    [ObservableProperty] private bool _bulkPublisherEnabled;
    [ObservableProperty] private int? _bulkYear;
    [ObservableProperty] private bool _bulkYearEnabled;
    [ObservableProperty] private string? _bulkGenre;
    [ObservableProperty] private bool _bulkGenreEnabled;
    [ObservableProperty] private bool _bulkManga;
    [ObservableProperty] private bool _bulkMangaEnabled;

    // Find & Replace Fields
    [ObservableProperty] private string _findText = string.Empty;
    [ObservableProperty] private string _replaceText = string.Empty;
    [ObservableProperty] private string _selectedReplaceColumn = "Title";

    public List<string> ReplaceColumns { get; } = new()
    {
        "Title", "Series", "Publisher", "Writer", "Genre", "Tags", "LanguageISO"
    };

    public bool CanSave => Comics.Any(c => c.IsDirty && !c.HasReadError) && !Comics.Any(c => c.HasErrors);
    public bool HasDirtyItems => Comics.Any(c => c.IsDirty);

    // Save report list
    public List<(string Path, Exception Exception)> SaveFailures { get; } = new();

    /// <summary>
    /// True only when nothing is left to lose. SaveAll can return with edits still unsaved: the CBR prompt was
    /// declined, the save was cancelled, or some rows failed validation.
    /// </summary>
    public bool CanCloseAfterSave => !HasDirtyItems && !SaveFailures.Any();

    /// <summary>
    /// Asks the user what to do with unsaved edits before an action that would reload the grid from disk.
    /// The argument describes the action (e.g. "refreshing the grid"). When no handler is attached
    /// (headless use), edits are never discarded silently: the action is cancelled instead.
    /// </summary>
    public Func<string, Task<UnsavedChangesChoice>>? ConfirmUnsavedChangesRequested;

    /// <summary>
    /// Returns true when it is safe to replace the grid contents from disk: nothing is unsaved, or the user chose
    /// to save (and every edit was saved) or to discard. Returns false to abort the pending action.
    /// </summary>
    public async Task<bool> ConfirmCanReloadAsync(string actionDescription)
    {
        if (!HasDirtyItems) return true;

        var choice = ConfirmUnsavedChangesRequested != null
            ? await ConfirmUnsavedChangesRequested(actionDescription)
            : UnsavedChangesChoice.Cancel;

        switch (choice)
        {
            case UnsavedChangesChoice.Save:
                await SaveAllCommand.ExecuteAsync(null);
                // SaveAll marks rows clean via dispatcher posts: let those run before checking
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                if (CanCloseAfterSave) return true;
                ProgressText = $"Cancelled: {Comics.Count(c => c.IsDirty)} comic(s) still have unsaved changes.";
                return false;
            case UnsavedChangesChoice.Discard:
                foreach (var item in Comics) item.IsDirty = false;
                return true;
            default:
                return false;
        }
    }

    // Event raised when save completes with errors, to open error window
    public event Action? SaveFinishedWithErrors;

    // Callback invoked when CBR files are about to be saved and require user confirmation
    public Func<IEnumerable<string>, Task<(bool Proceed, bool DoNotAskAgain)>>? ConfirmCbrConversionRequested;

    // Navigation Rail Collections & Filter State
    public ObservableCollection<NavRailGroupViewModel> PublisherGroups { get; } = new();
    public ObservableCollection<NavRailGroupViewModel> SeriesGroups { get; } = new();

    [ObservableProperty]
    private string? _selectedPublisherFilter;

    [ObservableProperty]
    private string? _selectedSeriesFilter;

    [ObservableProperty]
    private bool _hasActiveRailFilter;

    [ObservableProperty]
    private string _activeRailFilterDescription = string.Empty;

    // Health Dashboard Data
    public ObservableCollection<ComicItemViewModel> NeedsAttentionItems { get; } = new();

    [ObservableProperty]
    private int _needsAttentionTotalCount;

    // Last Batch Job & Rollback State
    [ObservableProperty]
    private InkTag.Core.Backup.BatchJobSummary? _lastBatchJob;

    [ObservableProperty]
    private bool _hasLastBatchJob;

    [ObservableProperty]
    private string _lastBatchJobSummaryText = "No recent batch jobs recorded";

    [ObservableProperty]
    private string _lastBatchJobDetailsText = "Tagging and bulk edits create automatic restore points with instant rollback.";

    [ObservableProperty]
    private string _lastBatchJobRollbackStatusText = string.Empty;

    // Dashboard Quick Action Events
    public event Action? RequestOpenBulkScrapeQueue;
    public event Action? RequestOpenRenameFiles;

    [RelayCommand]
    public void TriggerBulkAutoTag() => RequestOpenBulkScrapeQueue?.Invoke();

    /// <summary>Raised by the dashboard / Tools menu; the window checks the API key and calls <see cref="OpenTaggingWorkspaceAsync"/>.</summary>
    public event Action? RequestOpenTaggingWorkspace;

    [RelayCommand]
    public void TriggerTaggingWorkspace() => RequestOpenTaggingWorkspace?.Invoke();

    [ObservableProperty]
    private TaggingWorkspaceViewModel? _taggingWorkspace;

    /// <summary>Untagged, readable comics in the loaded library: the default review batch.</summary>
    public List<ComicItemViewModel> GetUntaggedReviewQueue() =>
        Comics.Where(c => !c.HasReadError && c.IsUntagged).ToList();

    public async Task OpenTaggingWorkspaceAsync(IEnumerable<ComicItemViewModel> queue)
    {
        var items = queue.ToList();
        if (items.Count == 0) return;

        TaggingWorkspace?.Dispose();
        var workspace = new TaggingWorkspaceViewModel(new InkTag.Core.Scrapers.MetadataScraperService(_settingsService), items);
        TaggingWorkspace = workspace;
        ActiveViewMode = MainWindowViewMode.TaggingWorkspace;
        await workspace.StartAsync();
    }

    [RelayCommand]
    public void CloseTaggingWorkspace()
    {
        TaggingWorkspace?.Dispose();
        TaggingWorkspace = null;
        UpdateNeedsAttentionItems();
        ActiveViewMode = MainWindowViewMode.Overview;
    }

    [RelayCommand]
    public void TriggerBulkRename() => RequestOpenRenameFiles?.Invoke();

    public MainWindowViewModel() : this(null)
    {
    }

    public MainWindowViewModel(InkTag.Core.Configuration.AppSettingsService? settingsService = null)
    {
        _settingsService = settingsService ?? new InkTag.Core.Configuration.AppSettingsService();
        _isInitializingLayoutState = true;
        try
        {
            var settings = _settingsService.Settings;
            IsRailVisible = settings.IsRailVisible;
            if (Enum.TryParse<MainWindowViewMode>(settings.LastActiveViewMode, ignoreCase: true, out var savedMode))
            {
                ActiveViewMode = savedMode;
            }
        }
        finally
        {
            _isInitializingLayoutState = false;
        }

        Comics.CollectionChanged += OnComicsCollectionChanged;
        BulkEditRules.Add(new BulkEditRuleViewModel());
        RefreshThemeFromSettings();
        RefreshLastBatchJob();
    }

    public void UpdateCounts()
    {
        TaggedCount = Comics.Count(c => !c.IsUntagged && !c.HasReadError);
        UntaggedCount = Comics.Count(c => c.IsUntagged && !c.HasReadError);
        ModifiedCount = Comics.Count(c => c.IsDirty && !c.HasReadError);
        ReadErrorCount = Comics.Count(c => c.HasReadError);
        TaggedPercentage = Comics.Count > 0 ? (int)Math.Round((double)TaggedCount / Comics.Count * 100.0) : 0;

        OnPropertyChanged(nameof(AllFilterLabel));
        OnPropertyChanged(nameof(UntaggedFilterLabel));
        OnPropertyChanged(nameof(ModifiedFilterLabel));
        OnPropertyChanged(nameof(ErrorsFilterLabel));

        UpdateNavRailGroups();
        UpdateNeedsAttentionItems();
        UpdateFilterStatus();
    }

    public void UpdateNavRailGroups()
    {
        var currentPub = SelectedPublisherFilter;
        var currentSer = SelectedSeriesFilter;

        var publishers = Comics
            .Where(c => !string.IsNullOrWhiteSpace(c.Publisher))
            .GroupBy(c => c.Publisher!.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key)
            .Select(g => new NavRailGroupViewModel(g.Key, g.Count(), g.Key)
            {
                IsSelected = string.Equals(g.Key, currentPub, StringComparison.OrdinalIgnoreCase)
            })
            .ToList();

        var series = Comics
            .Where(c => !string.IsNullOrWhiteSpace(c.Series))
            .GroupBy(c => c.Series!.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key)
            .Select(g => new NavRailGroupViewModel(g.Key, g.Count(), g.Key)
            {
                IsSelected = string.Equals(g.Key, currentSer, StringComparison.OrdinalIgnoreCase)
            })
            .ToList();

        PublisherGroups.Clear();
        foreach (var p in publishers) PublisherGroups.Add(p);

        SeriesGroups.Clear();
        foreach (var s in series) SeriesGroups.Add(s);
    }

    private void UpdateNeedsAttentionItems()
    {
        var attention = Comics
            .Where(c => c.HasReadError || c.IsUntagged || c.IsDirty)
            .OrderByDescending(c => c.HasReadError)
            .ThenByDescending(c => c.IsUntagged)
            .ThenByDescending(c => c.IsDirty)
            .ToList();

        NeedsAttentionTotalCount = attention.Count;

        NeedsAttentionItems.Clear();
        foreach (var item in attention.Take(30))
        {
            NeedsAttentionItems.Add(item);
        }
    }

    private void EnsureWorkspaceViewActive()
    {
        if (ActiveViewMode == MainWindowViewMode.Overview)
        {
            ActiveViewMode = MainWindowViewMode.Spreadsheet;
        }
    }

    [RelayCommand]
    public void InspectComic(ComicItemViewModel? comic)
    {
        if (comic == null) return;
        ActiveComic = comic;
        IsInspectorVisible = true;
        if (IsNarrowTier) IsInspectorOverlayOpen = true;
        EnsureWorkspaceViewActive();
    }

    [RelayCommand]
    public void ViewAllNeedsAttention()
    {
        FilterMode = ComicFilterMode.Untagged;
        SelectedPublisherFilter = null;
        SelectedSeriesFilter = null;
        UpdateRailFilterStatus();
        EnsureWorkspaceViewActive();
    }

    [RelayCommand]
    public void FilterByPublisher(string? publisher)
    {
        SelectedPublisherFilter = publisher;
        SelectedSeriesFilter = null;
        UpdateRailFilterStatus();
        ApplyFilter();
        EnsureWorkspaceViewActive();
    }

    [RelayCommand]
    public void FilterBySeries(string? series)
    {
        SelectedSeriesFilter = series;
        SelectedPublisherFilter = null;
        UpdateRailFilterStatus();
        ApplyFilter();
        EnsureWorkspaceViewActive();
    }

    [RelayCommand]
    public void ClearRailFilter()
    {
        SelectedPublisherFilter = null;
        SelectedSeriesFilter = null;
        UpdateRailFilterStatus();
        ApplyFilter();
    }

    private void UpdateRailFilterStatus()
    {
        if (!string.IsNullOrEmpty(SelectedSeriesFilter))
        {
            HasActiveRailFilter = true;
            ActiveRailFilterDescription = $"Series: {SelectedSeriesFilter}";
        }
        else if (!string.IsNullOrEmpty(SelectedPublisherFilter))
        {
            HasActiveRailFilter = true;
            ActiveRailFilterDescription = $"Publisher: {SelectedPublisherFilter}";
        }
        else
        {
            HasActiveRailFilter = false;
            ActiveRailFilterDescription = string.Empty;
        }

        foreach (var p in PublisherGroups)
        {
            p.IsSelected = string.Equals(p.Key, SelectedPublisherFilter, StringComparison.OrdinalIgnoreCase);
        }
        foreach (var s in SeriesGroups)
        {
            s.IsSelected = string.Equals(s.Key, SelectedSeriesFilter, StringComparison.OrdinalIgnoreCase);
        }
    }

    [RelayCommand]
    public void SelectSmartListAll()
    {
        SelectedPublisherFilter = null;
        SelectedSeriesFilter = null;
        UpdateRailFilterStatus();
        FilterMode = ComicFilterMode.All;
        EnsureWorkspaceViewActive();
    }

    [RelayCommand]
    public void SelectSmartListUntagged()
    {
        SelectedPublisherFilter = null;
        SelectedSeriesFilter = null;
        UpdateRailFilterStatus();
        FilterMode = ComicFilterMode.Untagged;
        EnsureWorkspaceViewActive();
    }

    [RelayCommand]
    public void SelectSmartListModified()
    {
        SelectedPublisherFilter = null;
        SelectedSeriesFilter = null;
        UpdateRailFilterStatus();
        FilterMode = ComicFilterMode.Modified;
        EnsureWorkspaceViewActive();
    }

    [RelayCommand]
    public void SelectSmartListErrors()
    {
        SelectedPublisherFilter = null;
        SelectedSeriesFilter = null;
        UpdateRailFilterStatus();
        FilterMode = ComicFilterMode.Errors;
        EnsureWorkspaceViewActive();
    }

    public void RefreshLastBatchJob()
    {
        try
        {
            var backupService = new InkTag.Core.Backup.MetadataBackupService();
            var batchJobs = backupService.ListBatchJobs(1);
            if (batchJobs.Count > 0)
            {
                LastBatchJob = batchJobs[0];
                HasLastBatchJob = true;
                LastBatchJobSummaryText = LastBatchJob.BatchJobId;

                string timeStr = LastBatchJob.Timestamp;
                if (DateTime.TryParse(LastBatchJob.Timestamp, out var dt))
                {
                    timeStr = dt.ToLocalTime().ToString("g");
                }
                LastBatchJobDetailsText = $"{LastBatchJob.OperationType} • {LastBatchJob.TotalBackups} file(s) affected • {timeStr}";
            }
            else
            {
                LastBatchJob = null;
                HasLastBatchJob = false;
                LastBatchJobSummaryText = "No recent batch jobs recorded";
                LastBatchJobDetailsText = "Tagging and bulk edits create automatic restore points with instant rollback.";
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogDebug($"[MainWindowViewModel] RefreshLastBatchJob failed: {ex.Message}");
            LastBatchJob = null;
            HasLastBatchJob = false;
            LastBatchJobSummaryText = "No recent batch jobs recorded";
            LastBatchJobDetailsText = string.Empty;
        }
    }

    [RelayCommand]
    public async Task RollbackLastBatchAsync()
    {
        if (LastBatchJob == null) return;
        if (!await ConfirmCanReloadAsync("rolling back the last batch")) return;

        try
        {
            string batchId = LastBatchJob.BatchJobId;
            ProgressText = $"Rolling back batch '{batchId}'...";
            var report = await Task.Run(() =>
            {
                var backupService = new InkTag.Core.Backup.MetadataBackupService();
                return backupService.RestoreBatchJob(batchId);
            });

            if (report.Failed == 0)
            {
                LastBatchJobRollbackStatusText = $"Successfully rolled back {report.Restored} file(s)!";
                ProgressText = $"Rollback complete: {report.Restored} file(s) restored.";
            }
            else
            {
                LastBatchJobRollbackStatusText = $"Rollback reported {report.Failed} failure(s).";
                ProgressText = $"Rollback finished with {report.Failed} failures.";
            }

            if (HasSelectedDirectory && Directory.Exists(SelectedDirectory))
            {
                await LoadDirectoryAsync();
            }
            RefreshLastBatchJob();
        }
        catch (Exception ex)
        {
            LastBatchJobRollbackStatusText = $"Rollback failed: {ex.Message}";
            ProgressText = $"Rollback failed: {ex.Message}";
        }
    }

    public void ApplyFilter()
    {
        var search = FilterSearchText?.Trim();
        var filtered = Comics.Where(comic =>
        {
            if (FilterMode == ComicFilterMode.Untagged && !comic.IsUntagged && comic != ActiveComic)
            {
                return false;
            }
            if (FilterMode == ComicFilterMode.Modified && !comic.IsDirty && comic != ActiveComic)
            {
                return false;
            }
            if (FilterMode == ComicFilterMode.Errors && !comic.HasReadError && comic != ActiveComic)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(SelectedSeriesFilter) &&
                !string.Equals(comic.Series, SelectedSeriesFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(SelectedPublisherFilter) &&
                !string.Equals(comic.Publisher, SelectedPublisherFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(search))
            {
                bool matches =
                    (!string.IsNullOrEmpty(comic.FileName) && comic.FileName.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(comic.Title) && comic.Title.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(comic.Series) && comic.Series.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(comic.Writer) && comic.Writer.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(comic.Publisher) && comic.Publisher.Contains(search, StringComparison.OrdinalIgnoreCase));

                if (!matches) return false;
            }

            return true;
        }).ToList();

        filtered = CoverWallSortMode switch
        {
            CoverWallSortMode.Series => filtered
                .OrderBy(c => string.IsNullOrWhiteSpace(c.Series) ? 1 : 0)
                .ThenBy(c => c.Series ?? c.FileName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => ParseIssueSortKey(c.Number))
                .ThenBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            CoverWallSortMode.IssueNumber => filtered
                .OrderBy(c => ParseIssueSortKey(c.Number))
                .ThenBy(c => c.Series ?? c.FileName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            CoverWallSortMode.Publisher => filtered
                .OrderBy(c => string.IsNullOrWhiteSpace(c.Publisher) ? 1 : 0)
                .ThenBy(c => c.Publisher ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Series ?? c.FileName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => ParseIssueSortKey(c.Number))
                .ToList(),
            CoverWallSortMode.UntaggedFirst => filtered
                .OrderByDescending(c => c.IsUntagged)
                .ThenBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => filtered
        };

        if (!DisplayedComics.SequenceEqual(filtered))
        {
            DisplayedComics.Clear();
            foreach (var item in filtered)
            {
                DisplayedComics.Add(item);
            }
        }

        UpdateFilterStatus();
        RebuildCoverWallRows();

        if (IsCoverWallView)
        {
            StartCoverWallThumbnailLoad();
        }
    }

    private static double ParseIssueSortKey(string? number)
    {
        if (string.IsNullOrWhiteSpace(number)) return double.MaxValue;
        return double.TryParse(number.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double val)
            ? val
            : double.MaxValue;
    }

    private readonly Dictionary<ComicItemViewModel, CancellationTokenSource> _coverWallItemCts = new();
    private readonly SemaphoreSlim _coverWallSemaphore = new(4, 4);

    public int ActiveCoverWallThumbnailLoadCount
    {
        get
        {
            lock (_coverWallItemCts)
            {
                return _coverWallItemCts.Count;
            }
        }
    }

    public void StartCoverWallThumbnailLoad()
    {
        CancelAllCoverWallThumbnailLoads();
        _coverWallCts = new CancellationTokenSource();

        // Only preload an initial viewport-sized window if no virtualized containers have
        // requested rows yet; VirtualizingStackPanel drives visible + buffer row loads.
        const int InitialViewportPreloadLimit = 24;
        var initialItems = DisplayedComics
            .Where(c => c.CoverImage == null && !c.HasReadError && !string.IsNullOrEmpty(c.FilePath))
            .Take(InitialViewportPreloadLimit)
            .ToList();

        if (initialItems.Count > 0)
        {
            RequestCoverWallThumbnails(initialItems);
        }
    }

    public void RequestCoverWallRowThumbnails(IReadOnlyList<ComicItemViewModel>? row)
    {
        if (row == null || row.Count == 0) return;
        RequestCoverWallThumbnails(row);
    }

    public void CancelCoverWallRowThumbnails(IReadOnlyList<ComicItemViewModel>? row)
    {
        if (row == null || row.Count == 0) return;
        lock (_coverWallItemCts)
        {
            foreach (var comic in row)
            {
                if (_coverWallItemCts.Remove(comic, out var cts))
                {
                    cts.Cancel();
                    cts.Dispose();
                }
            }
        }
    }

    private void CancelAllCoverWallThumbnailLoads()
    {
        _coverWallCts?.Cancel();
        _coverWallCts?.Dispose();
        _coverWallCts = null;

        lock (_coverWallItemCts)
        {
            foreach (var cts in _coverWallItemCts.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }
            _coverWallItemCts.Clear();
        }
    }

    private void RequestCoverWallThumbnails(IEnumerable<ComicItemViewModel> comics)
    {
        _coverWallCts ??= new CancellationTokenSource();
        var parentToken = _coverWallCts.Token;

        foreach (var comic in comics)
        {
            if (comic.CoverImage != null || comic.HasReadError || string.IsNullOrEmpty(comic.FilePath))
            {
                continue;
            }

            CancellationTokenSource itemCts;
            lock (_coverWallItemCts)
            {
                if (_coverWallItemCts.ContainsKey(comic))
                {
                    continue;
                }
                itemCts = CancellationTokenSource.CreateLinkedTokenSource(parentToken);
                _coverWallItemCts[comic] = itemCts;
            }

            _ = LoadSingleCoverWallThumbnailAsync(comic, itemCts);
        }
    }

    private async Task LoadSingleCoverWallThumbnailAsync(ComicItemViewModel comic, CancellationTokenSource itemCts)
    {
        var ct = itemCts.Token;
        try
        {
            await _coverWallSemaphore.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (ct.IsCancellationRequested) return;
                var (bitmap, hash) = await _coverService.LoadCoverWithHashAsync(comic.FilePath, ct).ConfigureAwait(false);
                if (bitmap != null && !ct.IsCancellationRequested)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        comic.CoverImage = bitmap;
                        comic.CoverHash = hash;
                    });
                }
            }
            finally
            {
                _coverWallSemaphore.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppLogger.LogDebug($"[CoverWall] Failed to load thumbnail for '{comic.FileName}': {ex.Message}");
        }
        finally
        {
            lock (_coverWallItemCts)
            {
                if (_coverWallItemCts.TryGetValue(comic, out var current) && ReferenceEquals(current, itemCts))
                {
                    _coverWallItemCts.Remove(comic);
                }
            }
            itemCts.Dispose();
        }
    }

    private void UpdateFilterStatus()
    {
        if (Comics.Count == 0)
        {
            FilterStatusText = "No comics loaded";
            return;
        }

        if (HasActiveRailFilter)
        {
            FilterStatusText = $"Showing {DisplayedComics.Count} of {Comics.Count} ({ActiveRailFilterDescription})";
        }
        else if (FilterMode == ComicFilterMode.Untagged)
        {
            FilterStatusText = $"Showing {DisplayedComics.Count} untagged of {Comics.Count} comics";
        }
        else if (FilterMode == ComicFilterMode.Modified)
        {
            FilterStatusText = $"Showing {DisplayedComics.Count} modified of {Comics.Count} comics";
        }
        else if (FilterMode == ComicFilterMode.Errors)
        {
            FilterStatusText = $"Showing {DisplayedComics.Count} errors of {Comics.Count} comics";
        }
        else
        {
            FilterStatusText = UntaggedCount > 0
                ? $"Showing {DisplayedComics.Count} of {Comics.Count} comics ({UntaggedCount} untagged)"
                : $"Showing {DisplayedComics.Count} of {Comics.Count} comics";
        }
    }

    private void OnComicsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (ComicItemViewModel item in e.NewItems)
            {
                item.PropertyChanged += OnComicItemPropertyChanged;
            }
        }
        if (e.OldItems != null)
        {
            foreach (ComicItemViewModel item in e.OldItems)
            {
                item.PropertyChanged -= OnComicItemPropertyChanged;
            }
        }
        UpdateCounts();
        ApplyFilter();
        OnPropertyChanged(nameof(CanSave));
    }

    private void OnComicItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ComicItemViewModel.IsDirty) || 
            e.PropertyName == nameof(ComicItemViewModel.HasErrors) ||
            e.PropertyName == nameof(ComicItemViewModel.HasReadError) ||
            e.PropertyName == nameof(ComicItemViewModel.IsUntagged) ||
            e.PropertyName == nameof(ComicItemViewModel.Title) ||
            e.PropertyName == nameof(ComicItemViewModel.Series) ||
            e.PropertyName == nameof(ComicItemViewModel.Publisher))
        {
            UpdateCounts();
            OnPropertyChanged(nameof(CanSave));
            if (FilterMode != ComicFilterMode.All || HasActiveRailFilter)
            {
                ApplyFilter();
            }
        }
    }

    private async void TriggerActiveComicCoverLoad()
    {
        if (ActiveComic == null) return;

        _coverLoadCts?.Cancel();
        _coverLoadCts?.Dispose();
        _coverLoadCts = new CancellationTokenSource();
        var ct = _coverLoadCts.Token;

        try
        {
            await ActiveComic.LoadCoverAsync(_coverService, ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            InkTag.Core.Logging.AppLogger.LogDebug($"[MainWindowViewModel] Cover load failed for '{ActiveComic?.FileName}': {ex.Message}");
        }
    }

    public void UpdateSelection(System.Collections.IList selectedItems)
    {
        _selectedComics.Clear();
        foreach (var item in selectedItems)
        {
            if (item is ComicItemViewModel vm)
            {
                _selectedComics.Add(vm);
            }
        }
        OnPropertyChanged(nameof(SelectedComicsCount));
        OnPropertyChanged(nameof(CanAutoTagSingle));
        OnPropertyChanged(nameof(AutoTagButtonTooltip));
    }

    public event Action? RequestSelectAll;

    [RelayCommand]
    private void SelectAll()
    {
        RequestSelectAll?.Invoke();
    }

    [RelayCommand]
    private void AddBulkRule()
    {
        BulkEditRules.Add(new BulkEditRuleViewModel());
    }

    [RelayCommand]
    private void RemoveBulkRule(BulkEditRuleViewModel? rule)
    {
        if (rule != null && BulkEditRules.Count > 1)
        {
            BulkEditRules.Remove(rule);
        }
    }

    [ObservableProperty]
    private bool _isSlowShareWarningVisible;

    [ObservableProperty]
    private string _slowShareWarningMessage = string.Empty;

    [RelayCommand]
    private void ClearBulkRules()
    {
        BulkEditRules.Clear();
        BulkEditRules.Add(new BulkEditRuleViewModel());
    }

    [RelayCommand]
    private void ApplyBulkRules()
    {
        var targets = (_selectedComics.Any() ? _selectedComics : DisplayedComics.ToList())
            .Where(c => !c.HasReadError).ToList();
        if (!targets.Any() || !BulkEditRules.Any()) return;

        foreach (var item in targets)
        {
            foreach (var rule in BulkEditRules)
            {
                item.ApplyBulkRule(rule);
            }
        }

        ProgressText = $"Applied {BulkEditRules.Count} bulk edit rule(s) to {targets.Count} items.";
    }

    [RelayCommand]
    private void CancelScan()
    {
        if (IsLoading && _scanCts != null && !_scanCts.IsCancellationRequested)
        {
            _scanCts.Cancel();
            ProgressText = "Cancelling scan...";
        }
    }

    [RelayCommand]
    private async Task LoadDirectoryAsync()
    {
        if (string.IsNullOrEmpty(SelectedDirectory) || !Directory.Exists(SelectedDirectory)) return;

        IsLoading = true;
        IsSlowShareWarningVisible = false;
        SlowShareWarningMessage = string.Empty;
        ProgressText = "Discovering comic files...";
        ProgressValue = 0;

        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;
        bool unseekableDetected = false;

        var progress = new Progress<ScanProgressReport>(report =>
        {
            if (report.IsUnseekableStream)
            {
                unseekableDetected = true;
                IsSlowShareWarningVisible = true;
                SlowShareWarningMessage = "Slow network share detected: Virtual FTP/FUSE mounts do not support archive seeking and require streaming entire files. For instant loading, mount your share via SMB/CIFS.";
            }

            if (report.Total > 0)
            {
                ProgressValue = (report.Processed * 100) / report.Total;
                double mb = (report.CurrentFileSizeBytes ?? 0) / (1024.0 * 1024.0);
                string sizeStr = mb > 0 ? $" ({mb:F0} MB)" : "";
                string unseekablePrefix = report.IsUnseekableStream ? "⚠️ Slow Virtual Share: " : "";
                string activeFileStr = !string.IsNullOrEmpty(report.CurrentFileName)
                    ? $" • {unseekablePrefix}Streaming '{report.CurrentFileName}'{sizeStr}..."
                    : "";
                ProgressText = $"Scanning: {report.Processed}/{report.Total} files ({ProgressValue}%){activeFileStr}";
            }
            else
            {
                ProgressText = "Discovering comic files...";
            }
        });

        try
        {
            Comics.Clear();
            ActiveComic = null;

            var items = await _scannerService.ScanDirectoryAsync(SelectedDirectory, IsRecursive, ct, progress);
            foreach (var item in items)
            {
                Comics.Add(item);
            }

            string tip = unseekableDetected ? " (Slow virtual share detected • Tip: Mount via SMB/CIFS for instant loading)" : "";
            if (ct.IsCancellationRequested)
            {
                ProgressText = $"Scan cancelled ({Comics.Count} files loaded{tip}).";
            }
            else
            {
                ProgressText = $"Loaded {Comics.Count} comics successfully{tip}.";
            }
        }
        catch (OperationCanceledException)
        {
            string tip = unseekableDetected ? " (Slow virtual share detected • Tip: Mount via SMB/CIFS for instant loading)" : "";
            ProgressText = $"Scan cancelled ({Comics.Count} files loaded{tip}).";
        }
        catch (Exception ex)
        {
            ProgressText = $"Load failed: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
            ProgressValue = 100;
        }
    }

    [RelayCommand]
    private void BulkApply()
    {
        var targets = (_selectedComics.Any() ? _selectedComics : DisplayedComics.ToList())
            .Where(c => !c.HasReadError).ToList();
        if (!targets.Any()) return;

        foreach (var item in targets)
        {
            if (BulkSeriesEnabled) item.Series = BulkSeries;
            if (BulkPublisherEnabled) item.Publisher = BulkPublisher;
            if (BulkYearEnabled) item.Year = BulkYear;
            if (BulkGenreEnabled) item.Genre = BulkGenre;
            if (BulkMangaEnabled) item.Manga = BulkManga;
        }
        
        ProgressText = $"Applied bulk modifications to {targets.Count} items.";
    }

    [RelayCommand]
    private void FindReplace()
    {
        if (string.IsNullOrEmpty(FindText)) return;
        var targets = (_selectedComics.Any() ? _selectedComics : DisplayedComics.ToList())
            .Where(c => !c.HasReadError).ToList();
        if (!targets.Any()) return;

        int modifiedCount = 0;
        foreach (var item in targets)
        {
            bool modified = false;
            switch (SelectedReplaceColumn)
            {
                case "Title":
                    if (item.Title != null && item.Title.Contains(FindText)) { item.Title = item.Title.Replace(FindText, ReplaceText); modified = true; }
                    break;
                case "Series":
                    if (item.Series != null && item.Series.Contains(FindText)) { item.Series = item.Series.Replace(FindText, ReplaceText); modified = true; }
                    break;
                case "Publisher":
                    if (item.Publisher != null && item.Publisher.Contains(FindText)) { item.Publisher = item.Publisher.Replace(FindText, ReplaceText); modified = true; }
                    break;
                case "Writer":
                    if (item.Writer != null && item.Writer.Contains(FindText)) { item.Writer = item.Writer.Replace(FindText, ReplaceText); modified = true; }
                    break;
                case "Genre":
                    if (item.Genre != null && item.Genre.Contains(FindText)) { item.Genre = item.Genre.Replace(FindText, ReplaceText); modified = true; }
                    break;
                case "Tags":
                    if (item.Tags != null && item.Tags.Contains(FindText)) { item.Tags = item.Tags.Replace(FindText, ReplaceText); modified = true; }
                    break;
                case "LanguageISO":
                    if (item.LanguageISO != null && item.LanguageISO.Contains(FindText)) { item.LanguageISO = item.LanguageISO.Replace(FindText, ReplaceText); modified = true; }
                    break;
            }
            if (modified) modifiedCount++;
        }

        ProgressText = $"Replaced text inside {modifiedCount} items.";
    }

    [RelayCommand]
    private async Task SaveAllAsync()
    {
        SaveFailures.Clear();
        var dirtyItems = Comics.Where(c => c.IsDirty && !c.HasReadError && !c.HasErrors).ToList();
        if (!dirtyItems.Any())
        {
            var itemsWithErrors = Comics.Where(c => c.IsDirty && c.HasErrors).ToList();
            if (itemsWithErrors.Any())
            {
                ProgressText = $"Cannot save: {itemsWithErrors.Count} comic(s) have validation errors. Please correct highlighted fields.";
            }
            else
            {
                ProgressText = "No unsaved changes detected.";
            }
            return;
        }

        var settingsService = new InkTag.Core.Configuration.AppSettingsService();
        var cbrItems = dirtyItems.Where(c => c.IsCbr).ToList();
        int cbrCount = cbrItems.Count;

        // Prompt confirmation if CBR conversions are present and preference is enabled
        if (cbrCount > 0 && settingsService.Settings.ConfirmCbrToCbzConversion && ConfirmCbrConversionRequested != null)
        {
            var (proceed, doNotAskAgain) = await ConfirmCbrConversionRequested(cbrItems.Select(c => c.FileName));
            if (!proceed)
            {
                ProgressText = "Save cancelled.";
                return;
            }

            if (doNotAskAgain)
            {
                var settings = settingsService.Settings;
                settings.ConfirmCbrToCbzConversion = false;
                settingsService.SaveSettings(settings);
            }
        }

        IsSaving = true;
        ProgressValue = 0;

        _saveCts?.Cancel();
        _saveCts?.Dispose();
        _saveCts = new CancellationTokenSource();

        var editor = new MetadataEditor();
        int total = dirtyItems.Count;
        int completed = 0;

        try
        {
            await Task.Run(() =>
            {
                foreach (var item in dirtyItems)
                {
                    _saveCts.Token.ThrowIfCancellationRequested();
                    completed++;
                    
                    var currentCompleted = completed;
                    var currentPath = item.FileName;
                    string originalPath = item.FilePath;
                    bool isCbr = item.IsCbr;

                    Dispatcher.UIThread.Post(() =>
                    {
                        ProgressValue = (double)currentCompleted / total * 100;
                        ProgressText = isCbr
                            ? $"Saving ({currentCompleted}/{total}): {currentPath} (CBR ➔ CBZ)..."
                            : $"Saving ({currentCompleted}/{total}): {currentPath}...";
                    });

                    try
                    {
                        editor.EditMetadata(originalPath, comicInfo =>
                        {
                            item.ApplyChangesToModel(comicInfo);
                        });

                        string targetPath = isCbr ? Path.ChangeExtension(originalPath, ".cbz") : originalPath;

                        Dispatcher.UIThread.Post(() =>
                        {
                            if (isCbr && File.Exists(targetPath))
                            {
                                string oldName = item.FileName;
                                item.UpdateFilePath(targetPath);
                                ProgressText = $"Converted {oldName} → {item.FileName}";
                            }
                            item.HasEmbeddedXml = true;
                            item.IsDirty = false;
                        });
                    }
                    catch (Exception ex)
                    {
                        Core.Logging.AppLogger.LogError($"Failed to save metadata to '{originalPath}': {ex.Message}", ex);
                        lock (SaveFailures)
                        {
                            SaveFailures.Add((item.FilePath, ex));
                        }
                    }
                }
            }, _saveCts.Token);
        }
        catch (OperationCanceledException)
        {
            ProgressText = "Saving operation cancelled.";
        }
        finally
        {
            IsSaving = false;
            ProgressValue = 100;

            if (SaveFailures.Any())
            {
                ProgressText = $"Completed with {SaveFailures.Count} failures.";
                SaveFinishedWithErrors?.Invoke();
            }
            else
            {
                ProgressText = cbrCount > 0
                    ? $"Saved {total} comic(s) successfully ({cbrCount} converted to .cbz)."
                    : "All modifications saved successfully.";

                // Check for Komga auto-sync on save
                if (settingsService.Settings.KomgaAutoSyncOnSave && dirtyItems.Count > 0)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var syncList = dirtyItems.Select(c => (c.FilePath, c.ToModel())).ToList();
                            var syncService = new InkTag.Core.Komga.KomgaSyncService(settingsService);
                            if (syncService.IsConfigured)
                            {
                                var report = await syncService.SyncMultipleComicsAsync(syncList);
                                if (report.IsSuccess && (report.BooksAnalyzed > 0 || report.SeriesAnalyzed > 0))
                                {
                                    Dispatcher.UIThread.Post(() =>
                                    {
                                        ProgressText = $"Saved & auto-synced with Komga (Refreshed {report.BooksAnalyzed} books).";
                                    });
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            InkTag.Core.Logging.AppLogger.LogWarning($"[MainWindowViewModel] Background Komga auto-sync failed: {ex.Message}");
                        }
                    });
                }
            }

            // Every saved item has now flipped to HasEmbeddedXml=true / IsDirty=false, so recompute
            // the untagged / modified counts and re-apply the active filter. Mirrors the explicit
            // refresh the bulk auto-tag apply path performs, and covers any item whose
            // PropertyChanged notifications were coalesced (e.g. HasEmbeddedXml already true).
            UpdateCounts();
            ApplyFilter();

            OnPropertyChanged(nameof(CanSave));
        }
    }

    [RelayCommand]
    public async Task SyncToKomgaAsync()
    {
        var items = (_selectedComics.Any() ? _selectedComics : DisplayedComics.ToList());
        if (!items.Any())
        {
            ProgressText = "No comics selected or available to sync with Komga.";
            return;
        }

        var settingsService = new InkTag.Core.Configuration.AppSettingsService();
        var syncService = new InkTag.Core.Komga.KomgaSyncService(settingsService);
        if (!syncService.IsConfigured)
        {
            ProgressText = "Komga server is not configured. Go to Settings > Komga Integration to connect.";
            return;
        }

        IsSaving = true;
        ProgressValue = 0;
        ProgressText = $"Syncing {items.Count} comic(s) with Komga server...";

        var syncList = items.Select(c => (c.FilePath, c.ToModel())).ToList();
        var progress = new Progress<double>(p =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                ProgressValue = p * 100;
            });
        });

        try
        {
            var report = await Task.Run(() => syncService.SyncMultipleComicsAsync(syncList, progress));
            if (report.IsSuccess)
            {
                ProgressText = $"Komga Sync: Refreshed {report.BooksAnalyzed} books, {report.SeriesAnalyzed} series, and {report.CollectionsSynced} collections.";
            }
            else
            {
                ProgressText = $"Komga Sync completed with {report.Failures.Count} warnings/failures.";
            }
        }
        catch (Exception ex)
        {
            ProgressText = $"Komga Sync failed: {ex.Message}";
        }
        finally
        {
            IsSaving = false;
            ProgressValue = 100;
        }
    }

    [RelayCommand]
    private async Task ExportCsvAsync(string? savePath)
    {
        if (string.IsNullOrEmpty(savePath)) return;

        try
        {
            var csv = new StringBuilder();
            csv.AppendLine("File Path,File Name,Title,Series,Number,Volume,Publisher,Year,Genre,Tags,Writer,LanguageISO,Manga");

            foreach (var item in Comics)
            {
                var line = $"{EscapeCsv(item.FilePath)},{EscapeCsv(item.FileName)},{EscapeCsv(item.Title)},{EscapeCsv(item.Series)},{EscapeCsv(item.Number)},{item.Volume},{EscapeCsv(item.Publisher)},{item.Year},{EscapeCsv(item.Genre)},{EscapeCsv(item.Tags)},{EscapeCsv(item.Writer)},{EscapeCsv(item.LanguageISO)},{(item.Manga ? "Yes" : "No")}";
                csv.AppendLine(line);
            }

            await File.WriteAllTextAsync(savePath, csv.ToString(), Encoding.UTF8);
            ProgressText = $"Exported details to CSV successfully at: {Path.GetFileName(savePath)}";
        }
        catch (Exception ex)
        {
            ProgressText = $"CSV Export failed: {ex.Message}";
        }
    }

    private static string EscapeCsv(string? val)
    {
        if (string.IsNullOrEmpty(val)) return string.Empty;
        if (val.Contains(",") || val.Contains("\"") || val.Contains("\n") || val.Contains("\r"))
        {
            return $"\"{val.Replace("\"", "\"\"")}\"";
        }
        return val;
    }

    [RelayCommand]
    public async Task CheckForUpdatesAsync()
    {
        try
        {
            UpdateStatusText = "Checking for updates...";
            var result = await UpdateService.CheckForUpdatesAsync(forceCheck: true);
            _pendingUpdateInfo = result.UpdateInfo;
            _pendingReleaseUrl = result.ReleaseUrl;
            IsUpdateAvailable = result.Kind == UpdateStatusKind.UpdateAvailable;
            UpdateStatusText = result.Message;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("Error in CheckForUpdatesAsync command handler.", ex);
            UpdateStatusText = $"Update check failed: {ex.Message}";
        }
    }

    [RelayCommand]
    public async Task ApplyUpdateAsync()
    {
        if (_pendingUpdateInfo == null && string.IsNullOrEmpty(_pendingReleaseUrl)) return;
        try
        {
            if (_pendingUpdateInfo != null)
            {
                UpdateStatusText = "Downloading update...";
            }
            else
            {
                UpdateStatusText = "Opening GitHub Releases page...";
            }

            await UpdateService.DownloadAndApplyUpdateAsync(_pendingUpdateInfo, _pendingReleaseUrl, progress =>
            {
                Dispatcher.UIThread.Post(() => UpdateStatusText = $"Downloading update: {progress}%");
            });
        }
        catch (Exception ex)
        {
            AppLogger.LogError("Error in ApplyUpdateAsync command handler.", ex);
            UpdateStatusText = $"Failed to apply update: {ex.Message}";
        }
    }

    [RelayCommand]
    public void OpenLogs()
    {
        AppLogger.LogInfo("User requested opening log directory from UI.");
        AppLogger.OpenLogFolder();
    }

    [RelayCommand]
    public async Task RefreshGridAsync()
    {
        if (!string.IsNullOrEmpty(SelectedDirectory) && System.IO.Directory.Exists(SelectedDirectory))
        {
            if (!await ConfirmCanReloadAsync("refreshing the grid")) return;
            await LoadDirectoryCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand]
    public void ToggleInspector()
    {
        if (IsNarrowTier)
        {
            bool open = !IsInspectorOverlayOpen;
            IsInspectorOverlayOpen = open;
            if (open) IsRailOverlayOpen = false;
        }
        else
        {
            IsInspectorVisible = !IsInspectorVisible;
        }
    }

    public void Dispose()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = null;

        _coverLoadCts?.Cancel();
        _coverLoadCts?.Dispose();
        _coverLoadCts = null;

        CancelAllCoverWallThumbnailLoads();
        _coverWallSemaphore.Dispose();

        _saveCts?.Cancel();
        _saveCts?.Dispose();
        _saveCts = null;
    }
}
