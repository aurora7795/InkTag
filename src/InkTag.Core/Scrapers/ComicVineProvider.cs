using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using InkTag.Core.Logging;

namespace InkTag.Core.Scrapers;

public class ComicVineProvider : IMetadataScraperProvider, IDisposable
{
    private readonly RateLimitedHttpClient _httpClient;
    private readonly ScraperCacheService? _cache;
    private readonly TimeSpan _cacheDuration = TimeSpan.FromDays(7);

    public string ProviderName => "ComicVine";
    public bool RequiresApiKey => true;
    public bool SupportsSeriesSearch => true;

    public ComicVineProvider(RateLimitedHttpClient? httpClient = null, ScraperCacheService? cache = null)
    {
        _httpClient = httpClient ?? new RateLimitedHttpClient();
        _cache = cache;
    }

    public void FlushCache() => _cache?.Flush();

    /// <summary>
    /// Flushes and releases the scraper cache (its debounced writer). Idempotent.
    /// </summary>
    public void Dispose()
    {
        _cache?.Dispose();
        GC.SuppressFinalize(this);
    }

    public async Task<IEnumerable<ComicSearchResult>> SearchAsync(ComicSearchQuery query, string apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("ComicVine API key is required.");
        }

        string rawQuery = $"{query.Series} {query.IssueNumber}".Trim();
        string cacheKey = $"cv_search_l50_{rawQuery}";

        string? json = _cache?.Get(cacheKey, _cacheDuration);
        if (string.IsNullOrEmpty(json))
        {
            string url = $"https://comicvine.gamespot.com/api/search/?api_key={Uri.EscapeDataString(apiKey)}&format=json&resources=issue&limit=50&query={Uri.EscapeDataString(rawQuery)}";
            json = await _httpClient.GetStringAsync(url, ct);
            if (IsValidSuccessPayload(json))
            {
                _cache?.Set(cacheKey, json);
            }
        }

        return ParseSearchResults(json, query);
    }

    public async Task<ComicInfo> FetchComicMetadataAsync(string issueId, string apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("ComicVine API key is required.");
        }

        string normalizedId = issueId.StartsWith("4000-") ? issueId : $"4000-{issueId}";
        string cacheKey = $"cv_issue_{normalizedId}";

        string? json = _cache?.Get(cacheKey, _cacheDuration);
        if (string.IsNullOrEmpty(json))
        {
            string url = $"https://comicvine.gamespot.com/api/issue/{normalizedId}/?api_key={Uri.EscapeDataString(apiKey)}&format=json";
            json = await _httpClient.GetStringAsync(url, ct);
            if (IsValidSuccessPayload(json))
            {
                _cache?.Set(cacheKey, json);
            }
        }

        var comic = ParseIssueDetails(json);

        // ComicVine keeps publisher/imprint on the volume — the issue payload has them null.
        string? volumeId = TryExtractVolumeId(json);
        await FillVolumePublisherAsync(comic, volumeId, apiKey, ct);

        return comic;
    }

    private static string? TryExtractVolumeId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("results", out var res) &&
                res.ValueKind == JsonValueKind.Object &&
                res.TryGetProperty("volume", out var vol) && vol.ValueKind == JsonValueKind.Object &&
                vol.TryGetProperty("id", out var idProp))
            {
                return idProp.ToString();
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    /// <summary>
    /// Fills <see cref="ComicInfo.Publisher"/> / <see cref="ComicInfo.Imprint"/> from the issue's
    /// VOLUME detail: ComicVine stores publisher and imprint on the volume, so the issue payload
    /// almost always returns them as null. Fails soft — a publisher lookup error never blocks
    /// metadata saving. The volume lookup is cached, so a whole batch of issues from one volume
    /// costs a single extra API hit.
    /// </summary>
    private async Task FillVolumePublisherAsync(ComicInfo comic, string? volumeId, string apiKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(volumeId)) return;
        if (!string.IsNullOrWhiteSpace(comic.Publisher) && !string.IsNullOrWhiteSpace(comic.Imprint)) return;

        try
        {
            string normalizedId = volumeId.StartsWith("4050-") ? volumeId : $"4050-{volumeId}";
            string cacheKey = $"cv_volume_{normalizedId}";

            string? json = _cache?.Get(cacheKey, _cacheDuration);
            if (string.IsNullOrEmpty(json))
            {
                string url = $"https://comicvine.gamespot.com/api/volume/{normalizedId}/?api_key={Uri.EscapeDataString(apiKey)}&format=json&field_list=id,name,publisher,imprint";
                json = await _httpClient.GetStringAsync(url, ct);
                if (IsValidSuccessPayload(json))
                {
                    _cache?.Set(cacheKey, json);
                }
            }

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var res) || res.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(comic.Publisher) &&
                res.TryGetProperty("publisher", out var pubObj) && pubObj.ValueKind == JsonValueKind.Object &&
                pubObj.TryGetProperty("name", out var pubName) && pubName.ValueKind == JsonValueKind.String)
            {
                comic.Publisher = pubName.GetString();
            }

            if (string.IsNullOrWhiteSpace(comic.Imprint) &&
                res.TryGetProperty("imprint", out var impObj) && impObj.ValueKind == JsonValueKind.Object &&
                impObj.TryGetProperty("name", out var impName) && impName.ValueKind == JsonValueKind.String)
            {
                comic.Imprint = impName.GetString();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) // Includes request timeouts, which also surface as OperationCanceledException
        {
            AppLogger.LogWarning($"ComicVine volume publisher/imprint lookup failed for volume '{volumeId}': {ex.Message}");
        }
    }

    public async Task<IEnumerable<SeriesSearchResult>> SearchSeriesAsync(string seriesTitle, string apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("ComicVine API key is required.");
        }

        string rawQuery = seriesTitle.Trim();
        var all = new List<SeriesSearchResult>();

        // ComicVine returns only 10 hits by default; popular titles (Batman, Spider-Man) have far more
        // volumes than that, so request the max page size and walk a few pages.
        for (int page = 0; page < MaxVolumeSearchPages; page++)
        {
            ct.ThrowIfCancellationRequested();
            string cacheKey = $"cv_series_search_l100_p{page}_{rawQuery}";

            string? json = _cache?.Get(cacheKey, _cacheDuration);
            if (string.IsNullOrEmpty(json))
            {
                string url = $"https://comicvine.gamespot.com/api/search/?api_key={Uri.EscapeDataString(apiKey)}&format=json&resources=volume&limit=100&page={page + 1}&query={Uri.EscapeDataString(rawQuery)}";
                json = await _httpClient.GetStringAsync(url, ct);
                if (IsValidSuccessPayload(json))
                {
                    _cache?.Set(cacheKey, json);
                }
            }

            var batch = ParseSeriesSearchResults(json).ToList();
            all.AddRange(batch);
            if (batch.Count < 100) break;
        }

        return all;
    }

    private const int MaxVolumeSearchPages = 3;
    private const double MaxConflictingConfidence = 0.65;

    /// <summary>
    /// Picks the volumes most likely to hold the file's issue. Title match comes first (an exact
    /// title beats a newer but differently-named volume such as "Batman Family"), then start year.
    /// </summary>
    public static IReadOnlyList<SeriesSearchResult> RankVolumes(IEnumerable<SeriesSearchResult> volumes, ComicSearchQuery query, int take = 3)
    {
        string wanted = NormalizeTitle(query.Series);
        var list = volumes.ToList();

        var exact = list.Where(v => NormalizeTitle(v.SeriesTitle) == wanted).ToList();
        var pool = exact.Count > 0
            ? exact
            : list.Where(v => !string.IsNullOrEmpty(wanted) && NormalizeTitle(v.SeriesTitle).Contains(wanted, StringComparison.Ordinal)).ToList();
        if (pool.Count == 0) pool = list;

        if (query.Year.HasValue)
        {
            int year = query.Year.Value;
            return pool
                .OrderBy(v => v.StartYear.HasValue && v.StartYear.Value <= year ? 0 : 1)
                .ThenBy(v => v.StartYear.HasValue ? Math.Abs(year - v.StartYear.Value) : int.MaxValue)
                .Take(take)
                .ToList();
        }

        return pool.OrderByDescending(v => v.CountOfIssues ?? 0).Take(take).ToList();
    }

    private static string NormalizeTitle(string title)
    {
        string t = CleanString(title ?? string.Empty).ToLowerInvariant();
        return t.StartsWith("the ") ? t.Substring(4) : t;
    }

    public async Task<IEnumerable<ComicSearchResult>> FetchSeriesIssuesAsync(string volumeId, string apiKey, int page = 1, int pageSize = 50, ComicSearchQuery? query = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("ComicVine API key is required.");
        }

        string cleanVolumeId = volumeId.StartsWith("4050-") ? volumeId.Substring(5) : volumeId;
        int offset = Math.Max(0, (page - 1) * pageSize);
        
        string issueFilter = string.Empty;
        if (!string.IsNullOrWhiteSpace(query?.IssueNumber))
        {
            string cleanNum = SplitWordPrefix(NormalizeIssueNumber(query.IssueNumber)).Number;
            // ComicVine stores fractions inconsistently ("½", "1/2", "0.5"), so fetch unfiltered and match locally
            bool isFraction = cleanNum.StartsWith("0.", StringComparison.Ordinal) || query.IssueNumber.Any(c => c is '\u00BC' or '\u00BD' or '\u00BE');
            if (cleanNum.Any(char.IsDigit) && !isFraction)
            {
                issueFilter = $",issue_number:{Uri.EscapeDataString(cleanNum)}";
            }
        }

        string cacheKey = $"cv_series_issues_{cleanVolumeId}_p{page}_s{pageSize}_f{issueFilter}";

        string? json = _cache?.Get(cacheKey, _cacheDuration);
        if (string.IsNullOrEmpty(json))
        {
            string url = $"https://comicvine.gamespot.com/api/issues/?api_key={Uri.EscapeDataString(apiKey)}&format=json&filter=volume:{cleanVolumeId}{issueFilter}&limit={pageSize}&offset={offset}&sort=cover_date:asc";
            json = await _httpClient.GetStringAsync(url, ct);
            if (IsValidSuccessPayload(json))
            {
                _cache?.Set(cacheKey, json);
            }
        }

        return ParseSeriesIssuesResults(json, query);
    }

    private IEnumerable<SeriesSearchResult> ParseSeriesSearchResults(string json)
    {
        var results = new List<SeriesSearchResult>();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (!root.TryGetProperty("status_code", out var status) || status.GetInt32() != 1)
        {
            return results;
        }

        if (!root.TryGetProperty("results", out var resultsArray) || resultsArray.ValueKind != JsonValueKind.Array)
        {
            return results;
        }

        foreach (var elem in resultsArray.EnumerateArray())
        {
            string id = elem.TryGetProperty("id", out var idProp) ? idProp.ToString() : string.Empty;
            string name = elem.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String ? nameProp.GetString() ?? "" : "";
            string siteUrl = elem.TryGetProperty("site_detail_url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String ? urlProp.GetString() ?? "" : "";
            string deck = elem.TryGetProperty("deck", out var deckProp) && deckProp.ValueKind == JsonValueKind.String ? deckProp.GetString() ?? "" : "";
            string fullDesc = elem.TryGetProperty("description", out var fullDescProp) && fullDescProp.ValueKind == JsonValueKind.String ? fullDescProp.GetString() ?? "" : "";

            string desc = "";
            string strippedDesc = StripHtml(fullDesc);
            string strippedDeck = StripHtml(deck);

            if (!string.IsNullOrWhiteSpace(strippedDesc))
            {
                desc = strippedDesc;
            }
            else if (!string.IsNullOrWhiteSpace(strippedDeck))
            {
                desc = strippedDeck;
            }

            string? aliases = null;
            if (elem.TryGetProperty("aliases", out var aliasesProp) && aliasesProp.ValueKind == JsonValueKind.String)
            {
                string rawAliases = aliasesProp.GetString() ?? "";
                if (!string.IsNullOrWhiteSpace(rawAliases))
                {
                    var aliasList = rawAliases.Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                              .Where(a => !string.IsNullOrWhiteSpace(a))
                                              .Distinct();
                    if (aliasList.Any())
                    {
                        aliases = string.Join(", ", aliasList);
                    }
                }
            }

            int? startYear = null;
            if (elem.TryGetProperty("start_year", out var yrProp))
            {
                if (yrProp.ValueKind == JsonValueKind.Number) startYear = yrProp.GetInt32();
                else if (yrProp.ValueKind == JsonValueKind.String && int.TryParse(yrProp.GetString(), out int y)) startYear = y;
            }

            int? issueCount = null;
            if (elem.TryGetProperty("count_of_issues", out var cntProp) && cntProp.ValueKind == JsonValueKind.Number)
            {
                issueCount = cntProp.GetInt32();
            }

            string publisher = "";
            if (elem.TryGetProperty("publisher", out var pubObj) && pubObj.ValueKind == JsonValueKind.Object)
            {
                if (pubObj.TryGetProperty("name", out var pName)) publisher = pName.GetString() ?? "";
            }

            string mediumUrl = "";
            string smallUrl = "";
            if (elem.TryGetProperty("image", out var imgObj) && imgObj.ValueKind == JsonValueKind.Object)
            {
                if (imgObj.TryGetProperty("medium_url", out var mUrl)) mediumUrl = mUrl.GetString() ?? "";
                if (imgObj.TryGetProperty("small_url", out var sUrl)) smallUrl = sUrl.GetString() ?? "";
            }

            results.Add(new SeriesSearchResult
            {
                VolumeId = id,
                SeriesTitle = name,
                Publisher = publisher,
                StartYear = startYear,
                CountOfIssues = issueCount,
                CoverUrl = mediumUrl,
                SmallCoverUrl = smallUrl,
                SiteDetailUrl = siteUrl,
                Description = desc,
                Aliases = aliases
            });
        }

        return results;
    }

    private IEnumerable<ComicSearchResult> ParseSeriesIssuesResults(string json, ComicSearchQuery? query = null)
    {
        var results = new List<ComicSearchResult>();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (!root.TryGetProperty("status_code", out var status) || status.GetInt32() != 1)
        {
            return results;
        }

        if (!root.TryGetProperty("results", out var resultsArray) || resultsArray.ValueKind != JsonValueKind.Array)
        {
            return results;
        }

        foreach (var elem in resultsArray.EnumerateArray())
        {
            string id = elem.TryGetProperty("id", out var idProp) ? idProp.ToString() : string.Empty;
            string name = elem.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String ? nameProp.GetString() ?? "" : "";
            string issueNum = elem.TryGetProperty("issue_number", out var numProp) ? numProp.ToString() : "";
            string coverDate = elem.TryGetProperty("cover_date", out var dateProp) && dateProp.ValueKind == JsonValueKind.String ? dateProp.GetString() ?? "" : "";
            string siteUrl = elem.TryGetProperty("site_detail_url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String ? urlProp.GetString() ?? "" : "";

            string volumeName = "";
            string volumeId = "";
            if (elem.TryGetProperty("volume", out var volObj) && volObj.ValueKind == JsonValueKind.Object)
            {
                if (volObj.TryGetProperty("name", out var vName)) volumeName = vName.GetString() ?? "";
                if (volObj.TryGetProperty("id", out var vId)) volumeId = vId.ToString();
            }

            string mediumUrl = "";
            string smallUrl = "";
            if (elem.TryGetProperty("image", out var imgObj) && imgObj.ValueKind == JsonValueKind.Object)
            {
                if (imgObj.TryGetProperty("medium_url", out var mUrl)) mediumUrl = mUrl.GetString() ?? "";
                if (imgObj.TryGetProperty("small_url", out var sUrl)) smallUrl = sUrl.GetString() ?? "";
            }

            var item = new ComicSearchResult
            {
                IssueId = id,
                VolumeId = volumeId,
                SeriesTitle = volumeName,
                IssueNumber = issueNum,
                IssueTitle = name,
                CoverDate = coverDate,
                CoverUrl = mediumUrl,
                SmallCoverUrl = smallUrl,
                SiteDetailUrl = siteUrl
            };

            if (query != null)
            {
                item.MatchConfidence = CalculateConfidence(item, query);
            }

            results.Add(item);
        }

        return results.OrderBy(ParseIssueNumberForSort).ThenBy(r => r.IssueNumber);
    }

    private static double ParseIssueNumberForSort(ComicSearchResult result)
    {
        if (string.IsNullOrWhiteSpace(result.IssueNumber)) return double.MaxValue;
        var match = Regex.Match(result.IssueNumber, @"\d+(\.\d+)?");
        if (match.Success && double.TryParse(match.Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double val))
        {
            return val;
        }
        return double.MaxValue;
    }


    private IEnumerable<ComicSearchResult> ParseSearchResults(string json, ComicSearchQuery query)
    {
        var results = new List<ComicSearchResult>();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (!root.TryGetProperty("status_code", out var status) || status.GetInt32() != 1)
        {
            return results;
        }

        if (!root.TryGetProperty("results", out var resultsArray) || resultsArray.ValueKind != JsonValueKind.Array)
        {
            return results;
        }

        foreach (var elem in resultsArray.EnumerateArray())
        {
            string id = elem.TryGetProperty("id", out var idProp) ? idProp.ToString() : string.Empty;
            string name = elem.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String ? nameProp.GetString() ?? "" : "";
            string issueNum = elem.TryGetProperty("issue_number", out var numProp) ? numProp.ToString() : "";
            string coverDate = elem.TryGetProperty("cover_date", out var dateProp) && dateProp.ValueKind == JsonValueKind.String ? dateProp.GetString() ?? "" : "";
            string siteUrl = elem.TryGetProperty("site_detail_url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String ? urlProp.GetString() ?? "" : "";

            string volumeName = "";
            string volumeId = "";
            if (elem.TryGetProperty("volume", out var volObj) && volObj.ValueKind == JsonValueKind.Object)
            {
                if (volObj.TryGetProperty("name", out var vName)) volumeName = vName.GetString() ?? "";
                if (volObj.TryGetProperty("id", out var vId)) volumeId = vId.ToString();
            }

            string mediumUrl = "";
            string smallUrl = "";
            if (elem.TryGetProperty("image", out var imgObj) && imgObj.ValueKind == JsonValueKind.Object)
            {
                if (imgObj.TryGetProperty("medium_url", out var mUrl)) mediumUrl = mUrl.GetString() ?? "";
                if (imgObj.TryGetProperty("small_url", out var sUrl)) smallUrl = sUrl.GetString() ?? "";
            }

            var item = new ComicSearchResult
            {
                IssueId = id,
                VolumeId = volumeId,
                SeriesTitle = volumeName,
                IssueNumber = issueNum,
                IssueTitle = name,
                CoverDate = coverDate,
                CoverUrl = mediumUrl,
                SmallCoverUrl = smallUrl,
                SiteDetailUrl = siteUrl
            };

            item.MatchConfidence = CalculateConfidence(item, query);
            results.Add(item);
        }

        return results.OrderByDescending(r => r.MatchConfidence);
    }

    public static double CalculateConfidence(ComicSearchResult result, ComicSearchQuery query, ulong? localCoverHash = null)
    {
        double textScore = 0.0;

        // Series title similarity
        if (!string.IsNullOrEmpty(query.Series) && !string.IsNullOrEmpty(result.SeriesTitle))
        {
            string cleanSearchSeries = CleanString(query.Series);
            string cleanResultSeries = CleanString(result.SeriesTitle);

            if (cleanSearchSeries.Equals(cleanResultSeries, StringComparison.OrdinalIgnoreCase))
            {
                textScore += 0.5;
            }
            else if (cleanResultSeries.Contains(cleanSearchSeries, StringComparison.OrdinalIgnoreCase) ||
                     cleanSearchSeries.Contains(cleanResultSeries, StringComparison.OrdinalIgnoreCase))
            {
                textScore += 0.3;
            }
        }

        bool hasIssueConflict = false;

        // Issue number similarity
        if (!string.IsNullOrEmpty(query.IssueNumber) && !string.IsNullOrEmpty(result.IssueNumber))
        {
            if (IssueNumbersMatch(query.IssueNumber, result.IssueNumber, result.SeriesTitle))
            {
                textScore += 0.40; // Exact issue match
            }
            else
            {
                textScore -= 0.35; // Distinct issue mismatch penalty
                // Only two real numbers can contradict each other ("Unknown" vs "99" is just missing data)
                hasIssueConflict = query.IssueNumber.Any(char.IsDigit) && result.IssueNumber.Any(char.IsDigit);
            }
        }

        int? candidateYear = null;
        if (!string.IsNullOrEmpty(result.CoverDate) &&
            DateTime.TryParse(result.CoverDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
        {
            candidateYear = date.Year;
        }
        else if (result.VolumeStartYear.HasValue)
        {
            candidateYear = result.VolumeStartYear.Value;
        }

        bool hasSevereYearMismatch = false;

        // Year similarity & mismatch penalty
        if (query.Year.HasValue && candidateYear.HasValue)
        {
            int yearDiff = Math.Abs(query.Year.Value - candidateYear.Value);
            if (yearDiff == 0)
            {
                textScore += 0.25; // Exact year match
            }
            else if (yearDiff == 1)
            {
                textScore += 0.15; // Adjacent year (publication/cover date difference)
            }
            else if (result.VolumeStartYear.HasValue && query.Year.Value >= result.VolumeStartYear.Value && query.Year.Value <= result.VolumeStartYear.Value + 60)
            {
                // The query year is within the valid publication lifespan of the matched series volume (e.g. Avengers 1963 run in 1969)
                textScore += 0.05;
            }
            else
            {
                hasSevereYearMismatch = true;
                textScore -= 0.40; // Severe mismatch penalty for different comic runs/decades
            }
        }
        else if (!query.Year.HasValue && textScore >= 0.89)
        {
            // If year was not specified in the file/query, grant slight bonus if series and issue matched cleanly
            textScore += 0.05;
        }

        textScore = Math.Clamp(textScore, 0.0, 1.0);
        result.ContradictsQuery = hasIssueConflict || hasSevereYearMismatch;

        // Visual Cover Similarity (if both local and online hashes are present)
        if (localCoverHash.HasValue && localCoverHash.Value != 0 && result.CoverHash.HasValue && result.CoverHash.Value != 0)
        {
            double visualSimilarity = InkTag.Core.Images.PerceptualHashService.CalculateSimilarity(localCoverHash.Value, result.CoverHash.Value);
            result.VisualSimilarity = visualSimilarity;

            // If there is a severe year mismatch, prevent visual override from promoting the wrong volume
            if (hasSevereYearMismatch)
            {
                return Math.Min(0.40, (textScore * 0.5) + (visualSimilarity * 0.5));
            }

            // Neighbouring issues and variants often share a cover layout. A lookalike cover on the wrong
            // issue number is worth reviewing, but must never be applied automatically.
            if (hasIssueConflict)
            {
                return Math.Min(MaxConflictingConfidence, (textScore * 0.5) + (visualSimilarity * 0.5));
            }

            // Visual Override Strategy:
            // If visual match is very high (>= 88%) and year is not contradictory, treat cover as confirmation (95%+ confidence)
            if (visualSimilarity >= 0.88)
            {
                return Math.Max(textScore, Math.Max(0.95, (textScore * 0.2) + (visualSimilarity * 0.8)));
            }
            if (visualSimilarity >= 0.75)
            {
                return Math.Max(textScore, (textScore * 0.6) + (visualSimilarity * 0.4)); // A good cover never lowers confidence
            }
            
            // For visual similarity below 75% (in the noise/ambiguous range), let text/issue/year heavily dominate
            return textScore;
        }

        return textScore;
    }

    private ComicInfo ParseIssueDetails(string json)
    {
        var comic = new ComicInfo();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (!root.TryGetProperty("status_code", out var status) || status.GetInt32() != 1)
        {
            return comic;
        }

        if (!root.TryGetProperty("results", out var res) || res.ValueKind != JsonValueKind.Object)
        {
            return comic;
        }

        string issueId = res.TryGetProperty("id", out var idProp) ? idProp.ToString() : "";

        if (res.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
        {
            comic.Title = nameProp.GetString();
        }

        if (res.TryGetProperty("issue_number", out var numProp))
        {
            comic.Number = numProp.ToString();
        }

        if (res.TryGetProperty("description", out var descProp) && descProp.ValueKind == JsonValueKind.String)
        {
            string rawHtml = descProp.GetString() ?? "";
            comic.Summary = StripHtml(rawHtml);
        }
        else if (res.TryGetProperty("deck", out var deckProp) && deckProp.ValueKind == JsonValueKind.String)
        {
            comic.Summary = deckProp.GetString();
        }

        if (res.TryGetProperty("cover_date", out var dateProp) && dateProp.ValueKind == JsonValueKind.String &&
            DateTime.TryParse(dateProp.GetString(), out var coverDate))
        {
            comic.Year = coverDate.Year;
            comic.Month = coverDate.Month;
            comic.Day = coverDate.Day;
        }

        string? volumeId = null;
        if (res.TryGetProperty("volume", out var volObj) && volObj.ValueKind == JsonValueKind.Object)
        {
            if (volObj.TryGetProperty("id", out var vId))
            {
                volumeId = vId.ToString();
            }
            if (volObj.TryGetProperty("name", out var vName))
            {
                comic.Series = vName.GetString();
            }
        }

        comic.Notes = GenerateTaggingNote(issueId, volumeId);

        if (res.TryGetProperty("site_detail_url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String)
        {
            comic.Web = urlProp.GetString();
        }

        // Parse Credits
        if (res.TryGetProperty("person_credits", out var persons) && persons.ValueKind == JsonValueKind.Array)
        {
            var writers = new List<string>();
            var pencillers = new List<string>();
            var inkers = new List<string>();
            var colorists = new List<string>();
            var letterers = new List<string>();
            var coverArtists = new List<string>();
            var editors = new List<string>();

            foreach (var person in persons.EnumerateArray())
            {
                string pName = person.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                string pRole = person.TryGetProperty("role", out var r) ? r.GetString() ?? "" : "";

                if (string.IsNullOrEmpty(pName)) continue;
                string roleLower = pRole.ToLowerInvariant();

                if (roleLower.Contains("writer") || roleLower.Contains("script")) writers.Add(pName);
                if (roleLower.Contains("penciller") || roleLower.Contains("artist") || roleLower.Contains("breakdowns")) pencillers.Add(pName);
                if (roleLower.Contains("inker") || roleLower.Contains("finishes")) inkers.Add(pName);
                if (roleLower.Contains("colorist") || roleLower.Contains("colors")) colorists.Add(pName);
                if (roleLower.Contains("letterer") || roleLower.Contains("letters")) letterers.Add(pName);
                if (roleLower.Contains("cover")) coverArtists.Add(pName);
                if (roleLower.Contains("editor")) editors.Add(pName);
            }

            if (writers.Any()) comic.Writer = string.Join(", ", writers.Distinct());
            if (pencillers.Any()) comic.Penciller = string.Join(", ", pencillers.Distinct());
            if (inkers.Any()) comic.Inker = string.Join(", ", inkers.Distinct());
            if (colorists.Any()) comic.Colorist = string.Join(", ", colorists.Distinct());
            if (letterers.Any()) comic.Letterer = string.Join(", ", letterers.Distinct());
            if (coverArtists.Any()) comic.CoverArtist = string.Join(", ", coverArtists.Distinct());
            if (editors.Any()) comic.Editor = string.Join(", ", editors.Distinct());
        }

        // Characters, Teams, Locations
        if (res.TryGetProperty("character_credits", out var chars) && chars.ValueKind == JsonValueKind.Array)
        {
            var charList = chars.EnumerateArray()
                .Select(c => c.TryGetProperty("name", out var n) ? n.GetString() : null)
                .Where(n => !string.IsNullOrEmpty(n));
            comic.Characters = string.Join(", ", charList!);
        }

        if (res.TryGetProperty("team_credits", out var teams) && teams.ValueKind == JsonValueKind.Array)
        {
            var teamList = teams.EnumerateArray()
                .Select(t => t.TryGetProperty("name", out var n) ? n.GetString() : null)
                .Where(n => !string.IsNullOrEmpty(n));
            comic.Teams = string.Join(", ", teamList!);
        }

        if (res.TryGetProperty("location_credits", out var locs) && locs.ValueKind == JsonValueKind.Array)
        {
            var locList = locs.EnumerateArray()
                .Select(l => l.TryGetProperty("name", out var n) ? n.GetString() : null)
                .Where(n => !string.IsNullOrEmpty(n));
            comic.Locations = string.Join(", ", locList!);
        }

        return comic;
    }

    public static string GenerateTaggingNote(string issueId, string? volumeId = null, double? visualSimilarity = null)
    {
        string version = InkTagVersion.Current;
        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        string volStr = !string.IsNullOrWhiteSpace(volumeId) ? $" [Volume ID {volumeId.Trim()}]" : "";
        string visualStr = visualSimilarity.HasValue ? $" [Cover Match {(int)Math.Round(visualSimilarity.Value * 100, MidpointRounding.AwayFromZero)}%]" : "";
        return $"Tagged with InkTag {version} using info from Comic Vine on {timestamp}. [Issue ID {issueId.Trim()}]{volStr}{visualStr}";
    }

    public static string CleanString(string input) => Regex.Replace(Regex.Replace(input, @"[^\w\s]", " "), @"\s+", " ").Trim();

    /// <summary>
    /// Canonical form of an issue number for comparison: "#005" is "5", "½" is "0.5", "-01" is "-1" and
    /// "Annual 1" is "annual 1". Signs and words are kept because they identify different issues.
    /// </summary>
    public static string NormalizeIssueNumber(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        string s = input.Trim().ToLowerInvariant();
        s = Regex.Replace(s, @"^(?:(?:#|no\.|issue|number)\s*)+", "");
        if (s == "1/2") s = "\u00BD";
        s = s.Replace("\u00BD", ".5").Replace("\u00BC", ".25").Replace("\u00BE", ".75").Replace('\u2212', '-');

        var match = Regex.Match(s, @"^(?<prefix>[^\d.\-]*)(?<sign>-?)(?<whole>\d*)(?<rest>.*)$", RegexOptions.Singleline);
        string whole = match.Groups["whole"].Value;
        string rest = Regex.Replace(match.Groups["rest"].Value, @"^\.0+$", "").TrimEnd();
        if (whole.Length == 0 && !Regex.IsMatch(rest, @"^\.\d")) return s;

        whole = whole.TrimStart('0');
        if (whole.Length == 0) whole = "0";

        // After a word the hyphen is a separator ("annual-1"), not a minus sign
        string prefix = Regex.Replace(match.Groups["prefix"].Value, @"\s+", " ").Trim();
        return prefix.Length > 0 ? $"{prefix} {whole}{rest}" : $"{match.Groups["sign"].Value}{whole}{rest}";
    }

    /// <summary>
    /// Whether a comic's issue number identifies the candidate issue. "Annual 1" also matches issue 1 of a
    /// volume whose title says "Annual", which is how ComicVine catalogues them.
    /// </summary>
    public static bool IssueNumbersMatch(string? wanted, string? candidateNumber, string? candidateSeries)
    {
        string a = NormalizeIssueNumber(wanted);
        string b = NormalizeIssueNumber(candidateNumber);
        if (a.Length == 0 || b.Length == 0) return false;
        if (a == b) return true;

        var (word, number) = SplitWordPrefix(a);
        return word.Length > 0 && number == b &&
            $" {CleanString(candidateSeries ?? string.Empty)} ".Contains($" {word} ", StringComparison.OrdinalIgnoreCase);
    }

    private static (string Word, string Number) SplitWordPrefix(string normalized)
    {
        var match = Regex.Match(normalized, @"^(?<word>[^\d]+?) (?<number>\d.*)$");
        return match.Success ? (match.Groups["word"].Value, match.Groups["number"].Value) : (string.Empty, normalized);
    }

    private static bool IsValidSuccessPayload(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("status_code", out var status) && status.GetInt32() == 1;
        }
        catch
        {
            return false;
        }
    }

    private static string StripHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;
        string clean = Regex.Replace(html, "<.*?>", string.Empty);
        return System.Net.WebUtility.HtmlDecode(clean).Trim();
    }
}
