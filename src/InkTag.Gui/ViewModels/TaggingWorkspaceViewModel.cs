using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InkTag.Core;
using InkTag.Core.Scrapers;
using InkTag.Gui.Services;

namespace InkTag.Gui.ViewModels;

/// <summary>How the field checkboxes are pre-selected for each candidate.</summary>
public enum WorkspaceMergeMode
{
    FillMissing,
    Overwrite
}

/// <summary>One row of the workspace diff table: current local value vs. candidate value.</summary>
public partial class WorkspaceFieldDiffViewModel : ObservableObject
{
    public string FieldName { get; }
    public string LocalValue { get; }
    public string OnlineValue { get; }
    public bool IsLocalMissing { get; }

    [ObservableProperty]
    private bool _isSelected;

    public WorkspaceFieldDiffViewModel(string fieldName, string localValue, string onlineValue)
    {
        FieldName = fieldName;
        IsLocalMissing = string.IsNullOrWhiteSpace(localValue);
        LocalValue = IsLocalMissing ? "<empty>" : localValue;
        OnlineValue = onlineValue;
    }

    public bool IsDifferent => IsLocalMissing || !string.Equals(LocalValue, OnlineValue, StringComparison.Ordinal);
}

/// <summary>
/// In-window review loop: walks a batch of comics, shows ranked candidates and a field diff for each,
/// and applies or skips them without opening a modal dialog.
/// </summary>
public partial class TaggingWorkspaceViewModel : ObservableObject, IDisposable
{
    private readonly MetadataScraperService _scraper;
    private readonly List<ComicItemViewModel> _queue;
    private CancellationTokenSource? _loadCts;
    private ComicInfo? _fetched;
    private ComicSearchQuery? _query;
    private ulong? _localCoverHash;
    private int _pageSwitchVersion;

    /// <summary>Loads the bitmap and perceptual hash for one archive page. Replaceable so tests need no real archive.</summary>
    public Func<string, int, CancellationToken, Task<(Bitmap? Bitmap, ulong Hash)>> PageLoader { get; set; } =
        (path, page, ct) => SharedImageResources.ArchiveCoverService.LoadCoverWithHashAsync(path, page, ct);

    /// <summary>Counts the image pages in an archive. Replaceable so tests need no real archive.</summary>
    public Func<string, int> PageCounter { get; set; } =
        path => new MetadataEditor().GetImageEntries(path).Count;

    public ObservableCollection<CandidateItemViewModel> Candidates { get; } = new();
    public ObservableCollection<WorkspaceFieldDiffViewModel> FieldDiffs { get; } = new();

    public int Total => _queue.Count;
    public int AppliedCount { get; private set; }
    public int SkippedCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current))]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    [NotifyPropertyChangedFor(nameof(IsFinished))]
    private int _currentIndex;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyAndNextCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyAndNextCommand))]
    private CandidateItemViewModel? _selectedCandidate;

    [ObservableProperty]
    private WorkspaceMergeMode _mergeMode = WorkspaceMergeMode.FillMissing;

    [ObservableProperty]
    private bool _removeIntroPage;

    [ObservableProperty]
    private string _parsedQueryText = string.Empty;

    [ObservableProperty]
    private Bitmap? _localCover;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageDisplayStatus))]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand))]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _pageIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageDisplayStatus))]
    [NotifyPropertyChangedFor(nameof(HasMultiplePages))]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand))]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _totalPages = 1;

    public bool HasMultiplePages => TotalPages > 1;
    public string PageDisplayStatus => $"Page {PageIndex + 1}/{TotalPages}";

    public ComicItemViewModel? Current => CurrentIndex >= 0 && CurrentIndex < _queue.Count ? _queue[CurrentIndex] : null;
    public bool IsFinished => Current == null;
    public string ProgressText => IsFinished
        ? $"Done: {AppliedCount} applied, {SkippedCount} skipped"
        : $"Reviewing {CurrentIndex + 1} of {Total}";

    /// <summary>Raised once when the last item has been applied or skipped.</summary>
    public event Action? Finished;

    public TaggingWorkspaceViewModel(MetadataScraperService scraper, IEnumerable<ComicItemViewModel> queue)
    {
        _scraper = scraper;
        _queue = queue.ToList();
    }

    /// <summary>Loads the first item. Call once after construction.</summary>
    public Task StartAsync() => LoadCurrentAsync();

    partial void OnMergeModeChanged(WorkspaceMergeMode value) => PreselectFields();

    partial void OnSelectedCandidateChanged(CandidateItemViewModel? value)
    {
        _ = LoadSelectedCandidateAsync(value);
    }

    private async Task LoadCurrentAsync()
    {
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        Candidates.Clear();
        FieldDiffs.Clear();
        _fetched = null;
        SelectedCandidate = null;
        RemoveIntroPage = false;
        PageIndex = 0;
        TotalPages = 1;
        _pageSwitchVersion++;
        OnPropertyChanged(nameof(ProgressText));

        var item = Current;
        if (item == null)
        {
            LocalCover = null;
            ParsedQueryText = string.Empty;
            StatusMessage = ProgressText;
            return;
        }

        IsBusy = true;
        StatusMessage = "Searching...";
        try
        {
            if (item.CoverImage == null && !string.IsNullOrEmpty(item.FilePath))
            {
                try
                {
                    await item.LoadCoverAsync(SharedImageResources.ArchiveCoverService, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // A missing cover must not stop the review: matching still works from the filename.
                    InkTag.Core.Logging.AppLogger.LogWarning($"Tagging workspace could not load cover: {ex.Message}");
                }
            }
            LocalCover = item.CoverImage;
            _localCoverHash = item.CoverHash != 0 ? item.CoverHash : null;
            await CountPagesAsync(item);

            _query = MetadataScraperService.ExtractQueryFromComicInfo(item.ToModel(), item.FilePath);
            ParsedQueryText = $"{_query.Series} #{_query.IssueNumber}{(_query.Year.HasValue ? $" ({_query.Year})" : "")}";

            ulong? hash = _localCoverHash;
            var results = (await _scraper.SearchCandidatesAsync(_query, ct))
                .OrderByDescending(r => r.MatchConfidence)
                .ToList();
            if (ct.IsCancellationRequested) return;

            foreach (var r in results)
            {
                Candidates.Add(new CandidateItemViewModel(r, hash, _query));
            }

            StatusMessage = Candidates.Count == 0 ? "No candidates found. Skip, or tag this one manually." : string.Empty;
            SelectedCandidate = Candidates.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusMessage = $"Search failed: {ex.Message}";
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsBusy = false;
        }
    }

    private async Task CountPagesAsync(ComicItemViewModel item)
    {
        if (string.IsNullOrEmpty(item.FilePath) || !System.IO.File.Exists(item.FilePath)) return;
        string path = item.FilePath;
        try
        {
            TotalPages = Math.Max(1, await Task.Run(() => PageCounter(path)));
        }
        catch (Exception ex)
        {
            InkTag.Core.Logging.AppLogger.LogWarning($"Tagging workspace could not count pages: {ex.Message}");
            TotalPages = 1;
        }
    }

    private bool CanGoPrevious() => PageIndex > 0;
    private bool CanGoNext() => PageIndex < TotalPages - 1;

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private Task PreviousPageAsync() => SwitchPageAsync(PageIndex - 1);

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private Task NextPageAsync() => SwitchPageAsync(PageIndex + 1);

    /// <summary>
    /// Shows another archive page (to inspect intro/ad pages) and recomputes every candidate's
    /// cover similarity and confidence against that page. Viewing a later page pre-checks "remove intro page".
    /// </summary>
    private async Task SwitchPageAsync(int pageIndex)
    {
        var item = Current;
        if (item == null || string.IsNullOrEmpty(item.FilePath) || pageIndex < 0 || pageIndex >= TotalPages) return;

        int version = ++_pageSwitchVersion;
        var ct = _loadCts?.Token ?? CancellationToken.None;
        try
        {
            var (bitmap, hash) = await PageLoader(item.FilePath, pageIndex, ct);
            if ((bitmap == null && hash == 0) || ct.IsCancellationRequested || version != _pageSwitchVersion) return;

            PageIndex = pageIndex;
            if (bitmap != null) LocalCover = bitmap;
            _localCoverHash = hash != 0 ? hash : null;
            if (pageIndex > 0) RemoveIntroPage = true;
            ReevaluateCandidates();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            InkTag.Core.Logging.AppLogger.LogWarning($"Tagging workspace could not load page {pageIndex}: {ex.Message}");
            StatusMessage = $"Could not load page {pageIndex + 1}: {ex.Message}";
        }
    }

    private void ReevaluateCandidates()
    {
        foreach (var candidate in Candidates)
        {
            if (_localCoverHash.HasValue) candidate.UpdateVisualSimilarity(_localCoverHash.Value);
            candidate.MatchConfidence = ComicVineProvider.CalculateConfidence(candidate.Result, _query ?? new ComicSearchQuery(), _localCoverHash);
        }
    }

    private async Task LoadSelectedCandidateAsync(CandidateItemViewModel? candidate)
    {
        FieldDiffs.Clear();
        _fetched = null;
        var item = Current;
        if (candidate == null || item == null) return;

        var ct = _loadCts?.Token ?? CancellationToken.None;
        try
        {
            var fetched = await _scraper.FetchMetadataAsync(candidate.Result.IssueId, ct);
            if (ct.IsCancellationRequested || !ReferenceEquals(candidate, SelectedCandidate)) return;
            _fetched = fetched;
            BuildDiffs(item.ToModel(), fetched);
            PreselectFields();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not load candidate: {ex.Message}";
        }
    }

    private void BuildDiffs(ComicInfo local, ComicInfo online)
    {
        FieldDiffs.Clear();
        foreach (var prop in typeof(ComicInfo).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || !prop.CanWrite) continue;
            if (prop.Name == nameof(ComicInfo.PageCount) || prop.Name == nameof(ComicInfo.Pages)) continue;

            string localVal = prop.GetValue(local)?.ToString() ?? "";
            string onlineVal = prop.GetValue(online)?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(onlineVal)) continue;

            FieldDiffs.Add(new WorkspaceFieldDiffViewModel(prop.Name, localVal, onlineVal));
        }
    }

    /// <summary>Sets each checkbox from the merge mode: fill-missing takes only empty fields, overwrite takes every difference.</summary>
    private void PreselectFields()
    {
        foreach (var f in FieldDiffs)
        {
            f.IsSelected = MergeMode == WorkspaceMergeMode.FillMissing ? f.IsLocalMissing : f.IsDifferent;
        }
    }

    private bool CanApply() => !IsBusy && SelectedCandidate != null && _fetched != null && Current != null;

    /// <summary>Applies the checked fields to the current comic (marking it modified) without advancing.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync() => await ApplyCurrentAsync();

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAndNextAsync()
    {
        if (await ApplyCurrentAsync())
        {
            await AdvanceAsync();
        }
    }

    [RelayCommand]
    private async Task SkipAsync()
    {
        if (Current == null) return;
        SkippedCount++;
        await AdvanceAsync();
    }

    private async Task<bool> ApplyCurrentAsync()
    {
        var item = Current;
        var fetched = _fetched;
        var candidate = SelectedCandidate;
        if (item == null || fetched == null || candidate == null) return false;

        try
        {
            if (RemoveIntroPage && !string.IsNullOrEmpty(item.FilePath) && System.IO.File.Exists(item.FilePath))
            {
                string path = item.FilePath;
                var strip = await Task.Run(() => new MetadataEditor().StripFirstPage(path));
                if (strip.Success) item.FilePath = strip.FilePath;
                RemoveIntroPage = false;
            }

            var model = item.ToModel();
            var fields = new HashSet<string>(FieldDiffs.Where(f => f.IsSelected).Select(f => f.FieldName));
            _scraper.ApplyMetadata(model, fetched, ScrapeMergeMode.SelectiveFields, fields);
            item.LoadFromModel(model);
            item.LastMatchConfidence = candidate.Result.VisualSimilarity ?? candidate.Result.MatchConfidence;
            item.IsDirty = true;
            AppliedCount++;
            StatusMessage = $"Applied to {item.FileName}. Save to write it to the archive.";
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Apply failed: {ex.Message}";
            return false;
        }
    }

    private async Task AdvanceAsync()
    {
        CurrentIndex++;
        await LoadCurrentAsync();
        if (IsFinished) Finished?.Invoke();
    }

    public void Dispose()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
    }
}
