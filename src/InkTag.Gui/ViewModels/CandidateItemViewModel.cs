using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using InkTag.Core.Images;
using InkTag.Core.Scrapers;
using InkTag.Gui.Services;

namespace InkTag.Gui.ViewModels;

public class CandidateItemViewModel : ObservableObject
{
    private static LruImageCache ImageCache => SharedImageResources.RemoteThumbnailCache;
    private static HttpClient SharedHttpClient => SharedImageResources.ThumbnailHttpClient;

    public ComicSearchResult Result { get; }
    private readonly ulong? _targetCoverHash;

    private Bitmap? _thumbnail;
    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (SetProperty(ref _thumbnail, value)) OnPropertyChanged(nameof(LargeCover));
        }
    }

    private Bitmap? _largeCover;
    /// <summary>Full-size cover for the hover preview; loaded on first request, falls back to the thumbnail.</summary>
    public Bitmap? LargeCover
    {
        get => _largeCover ?? Thumbnail;
        private set => SetProperty(ref _largeCover, value);
    }

    private bool _largeCoverRequested;

    public async Task EnsureLargeCoverAsync()
    {
        string url = !string.IsNullOrEmpty(Result.CoverUrl) ? Result.CoverUrl : Result.SmallCoverUrl;
        if (_largeCoverRequested || string.IsNullOrEmpty(url)) return;
        _largeCoverRequested = true;

        try
        {
            if (!ImageCache.TryGetValue(url, out var bitmap) || bitmap == null)
            {
                byte[] bytes = await SharedHttpClient.GetByteArrayAsync(url);
                using var ms = new MemoryStream(bytes);
                bitmap = new Bitmap(ms);
                ImageCache.Set(url, bitmap);
            }
            Dispatcher.UIThread.Post(() => LargeCover = bitmap);
        }
        catch
        {
            _largeCoverRequested = false; // allow a retry on the next hover
        }
    }

    private ulong? _coverHash;
    public ulong? CoverHash
    {
        get => _coverHash;
        set => SetProperty(ref _coverHash, value);
    }

    private double? _visualSimilarity;
    public double? VisualSimilarity
    {
        get => _visualSimilarity;
        set
        {
            if (SetProperty(ref _visualSimilarity, value))
            {
                OnPropertyChanged(nameof(VisualSimilarityBadge));
                OnPropertyChanged(nameof(HasVisualMatchBadge));
            }
        }
    }

    private bool _isTopVisualMatch;
    public bool IsTopVisualMatch
    {
        get => _isTopVisualMatch;
        set => SetProperty(ref _isTopVisualMatch, value);
    }

    public string SeriesTitle => Result.SeriesTitle;
    public string IssueNumber => Result.IssueNumber;
    public string IssueTitle => Result.IssueTitle;
    public string DisplayTitle => !string.IsNullOrWhiteSpace(IssueTitle) 
        ? (!string.IsNullOrEmpty(IssueNumber) ? $"#{IssueNumber} - {IssueTitle}" : IssueTitle)
        : (!string.IsNullOrEmpty(IssueNumber) ? $"#{IssueNumber}" : "");
    public string CoverDate => Result.CoverDate;
    public double MatchConfidence
    {
        get => Result.MatchConfidence;
        set
        {
            Result.MatchConfidence = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MatchConfidenceText));
        }
    }
    public string MatchConfidenceText => $"{(int)Math.Round(MatchConfidence * 100)}%";
    public string CoverUrl => !string.IsNullOrEmpty(Result.SmallCoverUrl) ? Result.SmallCoverUrl : Result.CoverUrl;

    public string VisualSimilarityBadge => VisualSimilarity.HasValue && VisualSimilarity.Value > 0 ? $"👁 {(int)Math.Round(VisualSimilarity.Value * 100)}% Cover Match" : "";
    public bool HasVisualMatchBadge => VisualSimilarity.HasValue && VisualSimilarity.Value >= 0.70;

    public event Action<CandidateItemViewModel>? OnCoverHashComputed;

    private readonly ComicSearchQuery? _currentQuery;

    public CandidateItemViewModel(ComicSearchResult result, ulong? targetCoverHash = null, ComicSearchQuery? currentQuery = null)
    {
        Result = result;
        _targetCoverHash = targetCoverHash;
        _currentQuery = currentQuery;

        if (result.CoverHash.HasValue && result.CoverHash.Value != 0)
        {
            CoverHash = result.CoverHash.Value;
            if (targetCoverHash.HasValue && targetCoverHash.Value != 0)
            {
                VisualSimilarity = PerceptualHashService.CalculateSimilarity(targetCoverHash.Value, CoverHash.Value);
                Result.VisualSimilarity = VisualSimilarity;
            }
        }

        _ = LoadThumbnailAsync();
    }

    public void UpdateVisualSimilarity(ulong targetHash)
    {
        if (CoverHash.HasValue && CoverHash.Value != 0)
        {
            VisualSimilarity = PerceptualHashService.CalculateSimilarity(targetHash, CoverHash.Value);
            Result.VisualSimilarity = VisualSimilarity;
        }
    }

    private async Task LoadThumbnailAsync()
    {
        if (string.IsNullOrEmpty(CoverUrl)) return;

        if (ImageCache.TryGetValue(CoverUrl, out var cachedBitmap) && cachedBitmap != null)
        {
            Thumbnail = cachedBitmap;
            if (SharedImageResources.TryGetCachedHash(CoverUrl, out var cachedHash))
            {
                ProcessCoverHash(cachedHash);
            }
            return;
        }

        try
        {
            byte[] bytes = await SharedHttpClient.GetByteArrayAsync(CoverUrl);
            using var ms = new MemoryStream(bytes);
            var bitmap = new Bitmap(ms);
            ImageCache.Set(CoverUrl, bitmap);

            // Compute perceptual dHash for online thumbnail
            ulong hash = PerceptualHashService.ComputeDHash(bytes);
            if (hash != 0)
            {
                SharedImageResources.SetCachedHash(CoverUrl, hash);
            }

            Dispatcher.UIThread.Post(() =>
            {
                Thumbnail = bitmap;
                if (hash != 0)
                {
                    ProcessCoverHash(hash);
                }
            });
        }
        catch
        {
            // Ignore cover load errors
        }
    }

    private void ProcessCoverHash(ulong hash)
    {
        CoverHash = hash;
        Result.CoverHash = hash;

        if (_targetCoverHash.HasValue && _targetCoverHash.Value != 0)
        {
            VisualSimilarity = PerceptualHashService.CalculateSimilarity(_targetCoverHash.Value, hash);
            Result.VisualSimilarity = VisualSimilarity;

            var query = _currentQuery ?? new ComicSearchQuery
            {
                Series = Result.SeriesTitle,
                IssueNumber = Result.IssueNumber
            };
            MatchConfidence = ComicVineProvider.CalculateConfidence(Result, query, _targetCoverHash);
        }

        OnCoverHashComputed?.Invoke(this);
    }
}
