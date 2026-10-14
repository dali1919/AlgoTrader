using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AlgoTrader.Application;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class FedRssDocumentSynchronizer(
    HttpClient http,
    IWebDocumentFetcher documentFetcher,
    string connection,
    DataHubOptions options,
    ILogger<FedRssDocumentSynchronizer> log, DocumentTextStorageOptions? textStorageOptions = null) : IFedRssDocumentSynchronizer
{
    private const int MaximumFeedBytes = 2_000_000;
    private const string ExtractorVersion = "fed-rss-v5-full-pdf";
    private readonly SqliteDocumentProvenanceStore _provenance = new(connection);
    private readonly SqliteDocumentIngestionStore _ingestion = new(connection);
    private string? _runId;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    public async Task<FedRssSyncReport> SynchronizeAsync(CancellationToken cancellationToken)
    {
        if (!await _syncGate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("Fed RSS synchronization already running");
        }

        var startedAt = DateTimeOffset.UtcNow;
        var discoveredItems = 0;
        var newDocuments = 0;
        var skippedItems = 0;
        var refreshedDocuments = 0;
        var unchangedDocuments = 0;
        var linkedDocuments = 0;
        var partialDocuments = 0;
        var failedDocuments = 0;
        var checkedFeeds = 0;
        var errors = new List<string>();

        try
        {
            options.Validate();
            await _provenance.InitializeAsync(cancellationToken);
            _runId = await _ingestion.BeginRunAsync("fed", "rss", JsonSerializer.Serialize(new
            {
                options.FedRssFeeds,
                options.MaxFedRssItemsPerFeed
            }), cancellationToken);

            foreach (var feed in options.FedRssFeeds.Take(10))
            {
                cancellationToken.ThrowIfCancellationRequested();
                checkedFeeds++;

                IReadOnlyList<RssItem> items;
                try
                {
                    items = await ReadFeedAsync(feed, cancellationToken);
                    discoveredItems += items.Count;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    log.LogWarning(exception, "Fed RSS import failed for {Feed}", feed);
                    errors.Add($"{feed}: {exception.GetType().Name}");
                    continue;
                }

                foreach (var item in items.Take(Math.Clamp(options.MaxFedRssItemsPerFeed, 1, 100)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!TryNormalizeItem(item, out var normalized))
                    {
                        skippedItems++;
                        var rejectedId = await _ingestion.BeginItemAsync(_runId, "fed-discovery", feed,
                            JsonSerializer.Serialize(new
                            {
                                item.Link,
                                item.Published,
                                item.CaptureId
                            }), cancellationToken);
                        if (item.CaptureId is not null)
                        {
                            await _ingestion.AttachCaptureAsync(rejectedId, item.CaptureId, cancellationToken);
                        }
                        await _ingestion.CompleteItemAsync(rejectedId, "quarantined", "InvalidFeedItem", cancellationToken);
                        continue;
                    }

                    try
                    {
                        var result = await ProcessItemAsync(normalized, cancellationToken);
                        newDocuments += result.NewDocuments;
                        refreshedDocuments += result.RefreshedDocuments;
                        unchangedDocuments += result.UnchangedDocuments;
                        linkedDocuments += result.LinkedDocuments;
                        partialDocuments += result.PartialDocuments;
                        failedDocuments += result.FailedDocuments;
                        skippedItems += result.SkippedItems;
                        errors.AddRange(result.Errors);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        failedDocuments++;
                        var message = $"{normalized.SourceUrl}: {exception.GetType().Name}";
                        errors.Add(message);
                        await RecordErrorAsync(
                            normalized.SourceUrl,
                            "process-item",
                            exception,
                            cancellationToken);
                        log.LogWarning(
                            exception,
                            "Fed RSS document processing failed for {SourceUrl}",
                            normalized.SourceUrl);
                    }
                }
            }

            log.LogInformation(
                "Fed RSS sync finished. Feeds={Feeds}, Discovered={Discovered}, Inserted={Inserted}, Refreshed={Refreshed}, Unchanged={Unchanged}, Linked={Linked}, Partial={Partial}, Failed={Failed}, Skipped={Skipped}",
                checkedFeeds,
                discoveredItems,
                newDocuments,
                refreshedDocuments,
                unchangedDocuments,
                linkedDocuments,
                partialDocuments,
                failedDocuments,
                skippedItems);

            await FinishCurrentRunAsync(cancellationToken);
            return new FedRssSyncReport(
                startedAt,
                DateTimeOffset.UtcNow,
                checkedFeeds,
                discoveredItems,
                newDocuments,
                refreshedDocuments,
                skippedItems,
                errors.ToArray(),
                unchangedDocuments,
                linkedDocuments,
                partialDocuments,
                failedDocuments,
                _runId);
        }
        finally
        {
            _runId = null;
            _syncGate.Release();
        }
    }

    public async Task<FedArchiveBackfillReport> BackfillArchivesAsync(
        int startYear,
        CancellationToken cancellationToken)
    {
        var currentYear = DateTimeOffset.UtcNow.Year;
        if (startYear is < 1936 || startYear > currentYear)
        {
            throw new ArgumentOutOfRangeException(
                nameof(startYear),
                $"The archive start year must be between 1936 and {currentYear}.");
        }

        if (!await _syncGate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("Fed document synchronization already running");
        }

        var startedAt = DateTimeOffset.UtcNow;
        var discovered = new Dictionary<string, NormalizedItem>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        var checkedIndexes = 0;
        var newDocuments = 0;
        var refreshedDocuments = 0;
        var unchangedDocuments = 0;
        var linkedDocuments = 0;
        var partialDocuments = 0;
        var failedDocuments = 0;
        var skippedItems = 0;

        try
        {
            options.Validate();
            await _provenance.InitializeAsync(cancellationToken);
            _runId = await _ingestion.BeginRunAsync("fed", "backfill", JsonSerializer.Serialize(new
            {
                StartYear = startYear
            }), cancellationToken);

            var pendingIndexes = new Queue<string>();
            pendingIndexes.Enqueue("https://www.federalreserve.gov/newsevents/pressreleases.htm");
            pendingIndexes.Enqueue("https://www.federalreserve.gov/newsevents/speeches-testimony.htm");
            pendingIndexes.Enqueue("https://www.federalreserve.gov/monetarypolicy/fomc_historical_year.htm");
            var visitedIndexes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            while (pendingIndexes.Count > 0 && visitedIndexes.Count < 500)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var indexUrl = pendingIndexes.Dequeue();
                if (!visitedIndexes.Add(indexUrl))
                {
                    continue;
                }

                WebDocumentFetchResult page;
                string indexCaptureId;
                try
                {
                    var trackedIndex = await FetchTrackedAsync(indexUrl, null, null, cancellationToken);
                    page = trackedIndex.Fetch;
                    indexCaptureId = trackedIndex.CaptureId;
                    await _provenance.CompleteAttemptAsync(new(trackedIndex.AttemptId, trackedIndex.CaptureId,
                        DateTimeOffset.UtcNow, page.Success ? page.IsPartial ? "partial" : "complete" : "failed", page.Error), cancellationToken);
                    checkedIndexes++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    errors.Add($"{indexUrl}: {exception.GetType().Name}");
                    await RecordErrorAsync(indexUrl, "archive-index", exception, cancellationToken);
                    continue;
                }

                if (!page.Success || string.IsNullOrWhiteSpace(page.Text))
                {
                    var error = page.Error ?? "NoArchiveIndexContent";
                    errors.Add($"{indexUrl}: {error}");
                    await RecordErrorAsync(indexUrl, "archive-index", error, cancellationToken);
                    continue;
                }

                foreach (var link in page.Links)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var canonicalUrl = CanonicalizeArchiveUrl(link.Url);
                    if (IsFedArchiveIndex(canonicalUrl, startYear, currentYear))
                    {
                        if (!visitedIndexes.Contains(canonicalUrl))
                        {
                            pendingIndexes.Enqueue(canonicalUrl);
                        }

                        continue;
                    }

                    if (!IsFedArchiveArticle(canonicalUrl))
                    {
                        continue;
                    }

                    var year = TryGetYearFromUrl(canonicalUrl, currentYear);
                    if (year < startYear || year > currentYear)
                    {
                        continue;
                    }

                    var title = WebUtility.HtmlDecode(link.Label).Trim();
                    if (title.Length == 0)
                    {
                        title = Path.GetFileNameWithoutExtension(new Uri(canonicalUrl).AbsolutePath);
                    }

                    var archiveReleaseDate = GetArchivePublicationDate(page.Text, title);
                    if (IsBeigeBookMonthUrl(canonicalUrl)
                        && archiveReleaseDate is { } beigeArchiveDate
                        && !IsBeigeBookDateInIssueMonth(canonicalUrl, beigeArchiveDate))
                    {
                        archiveReleaseDate = null;
                    }

                    var urlPublicationDate = GetPublicationDateFromUrl(canonicalUrl)
                        ?? GetBeigeBookIssueMonthDate(canonicalUrl);
                    var preferArchiveReleaseDate = IsArchiveReleaseDatePreferred(canonicalUrl);
                    var publishedAt = (preferArchiveReleaseDate
                            ? archiveReleaseDate ?? urlPublicationDate
                            : urlPublicationDate ?? archiveReleaseDate)
                        ?? new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    var item = new NormalizedItem(
                        canonicalUrl,
                        title,
                        string.Empty,
                        publishedAt, indexCaptureId);

                    discovered.TryAdd(canonicalUrl, item);
                }
            }

            foreach (var item in discovered.Values.OrderBy(item => item.PublishedAt))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var result = await ProcessItemAsync(item, cancellationToken);
                    newDocuments += result.NewDocuments;
                    refreshedDocuments += result.RefreshedDocuments;
                    unchangedDocuments += result.UnchangedDocuments;
                    linkedDocuments += result.LinkedDocuments;
                    partialDocuments += result.PartialDocuments;
                    failedDocuments += result.FailedDocuments;
                    skippedItems += result.SkippedItems;
                    errors.AddRange(result.Errors);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    failedDocuments++;
                    errors.Add($"{item.SourceUrl}: {exception.GetType().Name}: {exception.Message}");
                    await RecordErrorAsync(
                        item.SourceUrl,
                        "archive-document",
                        exception,
                        cancellationToken);
                    log.LogWarning(
                        exception,
                        "Fed archive document processing failed for {SourceUrl}",
                        item.SourceUrl);
                }
            }

            await FinishCurrentRunAsync(cancellationToken);
            return new FedArchiveBackfillReport(
                startedAt,
                DateTimeOffset.UtcNow,
                startYear,
                checkedIndexes,
                discovered.Count,
                newDocuments,
                refreshedDocuments,
                unchangedDocuments,
                linkedDocuments,
                partialDocuments,
                failedDocuments,
                skippedItems,
                errors.ToArray(),
                _runId);
        }
        finally
        {
            _runId = null;
            _syncGate.Release();
        }
    }

    private static string CanonicalizeArchiveUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return string.Empty;
        }

        return new UriBuilder(uri) { Fragment = string.Empty }.Uri.AbsoluteUri;
    }

    private static bool IsFedArchiveIndex(string url, int startYear, int currentYear)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !(string.Equals(uri.Host, "federalreserve.gov", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".federalreserve.gov", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var path = uri.AbsolutePath;
        var isKnownIndex = path.EndsWith("/pressreleases.htm", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/speeches-testimony.htm", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/press-release-archive.htm", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/speeches-archive.htm", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/testimony-archive.htm", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/fomc_historical_year.htm", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(path, @"/fomchistorical(?:19|20)\d{2}\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/(?:19|20)\d{2}-press\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/(?:19|20)\d{2}-press-fomc\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/(?:19|20)\d{2}-fomc-memos\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/(?:19|20)\d{2}-speeches\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/(?:19|20)\d{2}-testimony\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/press/all/(?:19|20)\d{2}all\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/speech/(?:19|20)\d{2}speech\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/testimony/(?:19|20)\d{2}testimony\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        if (!isKnownIndex)
        {
            return false;
        }

        var year = TryGetYearFromUrl(url, currentYear);
        return year == currentYear || year == currentYear + 1 || year >= startYear;
    }

    private static bool IsFedArchiveArticle(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !(string.Equals(uri.Host, "federalreserve.gov", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".federalreserve.gov", StringComparison.OrdinalIgnoreCase))
            || !(uri.AbsolutePath.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)
                || uri.AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var path = uri.AbsolutePath;
        if (Regex.IsMatch(path, @"/(?:19|20)\d{2}-(?:press|speeches|testimony)\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/(?:19|20)\d{2}all\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/(?:19|20)\d{2}-press-fomc\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/(?:19|20)\d{2}-fomc-memos\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(path, @"/(?:19|20)\d{2}(?:speech|testimony)\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || path.EndsWith("/pressreleases.htm", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/speeches-testimony.htm", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/fomc_historical_year.htm", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(path, @"/fomchistorical(?:19|20)\d{2}\.htm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || path.EndsWith("-archive.htm", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return path.Contains("/newsevents/pressreleases/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/newsevents/speech/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/newsevents/testimony/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/newsevents/press/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/boarddocs/speeches/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/monetarypolicy/", StringComparison.OrdinalIgnoreCase);
    }

    private static int TryGetYearFromUrl(string url, int fallbackYear)
    {
        var match = Regex.Match(
            url,
            @"(?<!\d)((?:19|20)\d{2})(?:\d{2}(?:\d{2})?)?(?!\d)",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
        return match.Success && int.TryParse(match.Groups[1].Value, Invariant, out var year)
            ? year
            : fallbackYear;
    }

    private static bool IsArchiveReleaseDatePreferred(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var path = uri.AbsolutePath;
        return path.Contains("/fomcminutes", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/monetarypolicy/files/", StringComparison.OrdinalIgnoreCase)
            || IsBeigeBookMonthPath(path);
    }

    private static bool IsBeigeBookMonthUrl(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && IsBeigeBookMonthPath(uri.AbsolutePath);
    }

    private static bool IsBeigeBookMonthPath(string path)
    {
        // These URLs encode the issue month, not the Beige Book's public release day.
        return Regex.IsMatch(
            path,
            @"/beigebook(?:19|20)\d{4}\.htm$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static DateTimeOffset? GetBeigeBookIssueMonthDate(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var match = Regex.Match(
            uri.AbsolutePath,
            @"/beigebook(?<year>(?:19|20)\d{2})(?<month>\d{2})\.htm$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success
            && int.TryParse(match.Groups["year"].Value, Invariant, out var year)
            && int.TryParse(match.Groups["month"].Value, Invariant, out var month)
            && month is >= 1 and <= 12
            ? new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero)
            : null;
    }

    private static bool IsBeigeBookDateInIssueMonth(string url, DateTimeOffset date)
    {
        var issueMonth = GetBeigeBookIssueMonthDate(url);
        return issueMonth is not null
            && issueMonth.Value.Year == date.Year
            && issueMonth.Value.Month == date.Month;
    }

    private static DateTimeOffset? GetBeigeBookPublicationDate(string text)
    {
        var titleAndLead = text[..Math.Min(text.Length, 500)];
        var match = Regex.Match(
            titleAndLead,
            @"\bBeige\s+Book\s*[-–—:]?\s*(?<date>(?:January|February|March|April|May|June|July|August|September|October|November|December)\s+\d{1,2},\s+\d{4})\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
        return match.Success
            && DateTimeOffset.TryParse(
                match.Groups["date"].Value,
                Invariant,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var publishedAt)
            ? publishedAt
            : null;
    }

    private static DateTimeOffset? GetArchivePublicationDate(string pageText, string title)
    {
        var titleIndex = pageText.LastIndexOf(title, StringComparison.OrdinalIgnoreCase);
        if (titleIndex <= 0)
        {
            return null;
        }

        var precedingText = pageText[..titleIndex];
        precedingText = precedingText[^Math.Min(precedingText.Length, 180)..];
        var matches = Regex.Matches(
            precedingText,
            @"\b(?:released|release\s+date)\s*:?[ \t]*(?<date>\d{1,2}/\d{1,2}/\d{4}|(?:January|February|March|April|May|June|July|August|September|October|November|December)\s+\d{1,2},\s+\d{4})\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

        for (var index = matches.Count - 1; index >= 0; index--)
        {
            if (DateTimeOffset.TryParse(
                matches[index].Groups["date"].Value,
                Invariant,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var publishedAt))
            {
                return publishedAt;
            }
        }

        return null;
    }

    private static DateTimeOffset? GetPublicationDateFromUrl(string url)
    {
        var match = Regex.Match(
            url,
            @"(?<!\d)((?:19|20)\d{2})(\d{2})(\d{2})(?!\d)",
            RegexOptions.CultureInvariant);
        if (!match.Success
            || !int.TryParse(match.Groups[1].Value, Invariant, out var year)
            || !int.TryParse(match.Groups[2].Value, Invariant, out var month)
            || !int.TryParse(match.Groups[3].Value, Invariant, out var day))
        {
            return null;
        }

        try
        {
            return new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private async Task<string> BeginTrackedAttemptAsync(string sourceUrl, string extractor, CancellationToken cancellationToken)
    {
        var attemptId = await _provenance.BeginAttemptAsync(sourceUrl, extractor, DateTimeOffset.UtcNow, cancellationToken);
        await _ingestion.BeginItemAsync(_runId ?? throw new InvalidOperationException("No active ingestion run"),
            extractor.EndsWith(":rss", StringComparison.Ordinal) ? "fed-rss" : "fed-fetch", sourceUrl,
            JsonSerializer.Serialize(new
            {
                Extractor = extractor
            }), cancellationToken, id: attemptId);
        return attemptId;
    }

    private async Task FinishCurrentRunAsync(CancellationToken cancellationToken)
    {
        var run = await _ingestion.GetRunAsync(_runId ?? throw new InvalidOperationException("No active ingestion run"), cancellationToken);
        if (run?.Pending == 0)
        {
            await _ingestion.FinishRunAsync(run.Id, cancellationToken);
        }
    }

    private async Task<TrackedDocumentFetch> FetchTrackedAsync(string sourceUrl, string? entityTag,
        DateTimeOffset? lastModified, CancellationToken cancellationToken)
    {
        var attemptId = await BeginTrackedAttemptAsync(sourceUrl, ExtractorVersion, cancellationToken);
        WebDocumentFetchResult fetch;
        try
        {
            fetch = await documentFetcher.FetchDocumentAsync(sourceUrl, entityTag, lastModified, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var failedId = Guid.NewGuid().ToString("N");
            var failedAt = DateTimeOffset.UtcNow;
            var error = exception.GetType().Name;
            await _provenance.SaveCaptureAsync(new(failedId, sourceUrl, sourceUrl, failedAt, null, null, null, null,
                null, false, error), cancellationToken);
            await _ingestion.AttachCaptureAsync(attemptId, failedId, cancellationToken);
            await _provenance.CompleteAttemptAsync(new(attemptId, failedId, failedAt, "failed", error), cancellationToken);
            throw;
        }

        var captureId = Guid.NewGuid().ToString("N");
        var capturedAt = DateTimeOffset.UtcNow;
        await _provenance.SaveCaptureAsync(new(captureId, sourceUrl, fetch.ResponseUrl ?? sourceUrl, capturedAt,
            fetch.HttpStatus, fetch.MediaType, fetch.EntityTag, fetch.LastModified, fetch.RawBytes, fetch.RawComplete, fetch.Error), cancellationToken);
        await _ingestion.AttachCaptureAsync(attemptId, captureId, cancellationToken);
        return new(attemptId, captureId, capturedAt, fetch);
    }

    private async Task<ItemSyncResult> ProcessItemAsync(
        NormalizedItem item,
        CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var newDocuments = 0;
        var refreshedDocuments = 0;
        var unchangedDocuments = 0;
        var linkedDocuments = 0;
        var partialDocuments = 0;
        var failedDocuments = 0;
        var skippedItems = 0;
        var id = CreateDocumentId(item.SourceUrl);
        var existing = await FindExistingAsync(item.SourceUrl, cancellationToken);

        var tracked = await FetchTrackedAsync(
            item.SourceUrl,
            existing?.EntityTag,
            existing?.LastModified,
            cancellationToken);
        var fetch = tracked.Fetch;
        var fetchedAt = tracked.CapturedAt;
        var publishedAt = item.PublishedAt;
        var availableDocumentText = fetch.NotModified && existing is not null
            ? existing.Text
            : fetch.Text;
        if (IsBeigeBookMonthUrl(item.SourceUrl)
            && !string.IsNullOrWhiteSpace(availableDocumentText))
        {
            var detectedPublication = GetBeigeBookPublicationDate(availableDocumentText);
            if (detectedPublication.HasValue)
            {
                publishedAt = detectedPublication.Value;
                item = item with
                {
                    PublicationCaptureId = fetch.NotModified ? null : tracked.CaptureId,
                    PublicationBasis = fetch.NotModified ? "cached-text-extracted" : "document-extracted"
                };
            }
        }

        item = item with
        {
            PublishedAt = publishedAt
        };

        if (fetch.NotModified && existing is not null)
        {
            var repairedDocumentType = GetDocumentType(item, isAsset: false, assetLabel: null);
            var repairedText = IsPdfDocument(fetch, item.SourceUrl) ? existing.Text : CleanFedText(existing.Text, item.Title);
            var repaired = await PersistDocumentAsync(
                existing.Id,
                item.SourceUrl,
                item.Title,
                publishedAt,
                repairedText,
                repairedDocumentType,
                existing.ExtractionStatus,
                parentDocumentId: null,
                fetch.EntityTag ?? existing.EntityTag,
                fetch.LastModified ?? existing.LastModified,
                fetchedAt,
                cancellationToken,
                tracked,
                item.PublicationBasis,
                item.PublicationCaptureId);

            refreshedDocuments += repaired.Changed ? 1 : 0;
            unchangedDocuments += repaired.Changed ? 0 : 1;
            partialDocuments += existing.ExtractionStatus is "partial" or "landing_page_only" ? 1 : 0;
            failedDocuments += existing.ExtractionStatus == "failed" ? 1 : 0;
            foreach (var link in await ReadStoredAssetsAsync(existing.Id, cancellationToken))
            {
                var assetResult = await ProcessAssetAsync(item, existing.Id, link, cancellationToken);
                newDocuments += assetResult.NewDocuments;
                refreshedDocuments += assetResult.RefreshedDocuments;
                unchangedDocuments += assetResult.UnchangedDocuments;
                linkedDocuments += assetResult.LinkedDocuments;
                partialDocuments += assetResult.PartialDocuments;
                failedDocuments += assetResult.FailedDocuments;
                skippedItems += assetResult.SkippedItems;
                errors.AddRange(assetResult.Errors);
            }

            return new(
                newDocuments, refreshedDocuments, unchangedDocuments, linkedDocuments,
                partialDocuments, failedDocuments, skippedItems, errors);
        }

        var sourceText = fetch.Success && !fetch.NotModified
            ? fetch.Text
            : null;
        var hasPageText = !string.IsNullOrWhiteSpace(sourceText);
        var text = IsPdfDocument(fetch, item.SourceUrl)
            ? sourceText ?? string.Empty
            : hasPageText ? CleanFedText(sourceText!, item.Title) : BuildRssFallback(item);

        var documentType = GetDocumentType(item, isAsset: false, assetLabel: null);
        var assetCandidates = fetch.Success
            ? GetPrimaryAssetLinks(fetch.Links, documentType)
            : Array.Empty<WebDocumentLink>();
        var isExpectedLandingPage = documentType is "minutes" or "projections"
            && (assetCandidates.Count > 0 || text.Length < 5_000);
        var pageStatus = fetch.Success && !fetch.IsPartial && hasPageText
            ? isExpectedLandingPage ? "landing_page_only" : "complete"
            : "partial";

        var persist = await PersistDocumentAsync(
            existing?.Id ?? id,
            item.SourceUrl,
            item.Title,
            publishedAt,
            text,
            documentType,
            pageStatus,
            parentDocumentId: null,
            fetch.Success ? fetch.EntityTag : null,
            fetch.Success ? fetch.LastModified : null,
            fetchedAt,
            cancellationToken,
            tracked,
            item.PublicationBasis,
            item.PublicationCaptureId);

        newDocuments += persist.Inserted ? 1 : 0;
        refreshedDocuments += persist.Changed && !persist.Inserted ? 1 : 0;
        unchangedDocuments += !persist.Changed && !persist.Inserted ? 1 : 0;
        partialDocuments += pageStatus is "partial" or "landing_page_only" ? 1 : 0;

        if (!fetch.Success && fetch.Error is not null)
        {
            failedDocuments++;
            errors.Add($"{item.SourceUrl}: fetch {fetch.Error}");
            await RecordErrorAsync(
                item.SourceUrl,
                "fetch-page",
                fetch.Error,
                cancellationToken);
        }

        if (!fetch.Success || fetch.NotModified)
        {
            return new(
                newDocuments, refreshedDocuments, unchangedDocuments, linkedDocuments,
                partialDocuments, failedDocuments, 0, errors);
        }

        if (isExpectedLandingPage && assetCandidates.Count == 0)
        {
            await UpdateExtractionStatusAsync(
                existing?.Id ?? id,
                "landing_page_only",
                cancellationToken);
        }

        foreach (var link in assetCandidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var assetResult = await ProcessAssetAsync(
                item,
                existing?.Id ?? id,
                link,
                cancellationToken);
            newDocuments += assetResult.NewDocuments;
            refreshedDocuments += assetResult.RefreshedDocuments;
            unchangedDocuments += assetResult.UnchangedDocuments;
            linkedDocuments += assetResult.LinkedDocuments;
            partialDocuments += assetResult.PartialDocuments;
            failedDocuments += assetResult.FailedDocuments;
            skippedItems += assetResult.SkippedItems;
            errors.AddRange(assetResult.Errors);
        }

        return new(
            newDocuments, refreshedDocuments, unchangedDocuments, linkedDocuments,
            partialDocuments, failedDocuments, skippedItems, errors);
    }

    private async Task<ItemSyncResult> ProcessAssetAsync(
        NormalizedItem parent,
        string parentId,
        WebDocumentLink link,
        CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var existing = await FindExistingAsync(link.Url, cancellationToken);
        var tracked = await FetchTrackedAsync(
            link.Url,
            existing?.EntityTag,
            existing?.LastModified,
            cancellationToken);
        var fetch = tracked.Fetch;
        var fetchedAt = tracked.CapturedAt;
        var assetType = GetDocumentType(parent, isAsset: true, link.Label);
        var assetId = existing?.Id ?? CreateDocumentId(link.Url);

        if (fetch.NotModified && existing is not null)
        {
            var repairTitle = string.IsNullOrWhiteSpace(link.Label)
                ? $"{parent.Title} — {assetType}"
                : $"{parent.Title} — {link.Label}";
            var cleanedText = IsPdfDocument(fetch, link.Url) ? existing.Text : CleanFedText(existing.Text, repairTitle);
            var repaired = await PersistDocumentAsync(
                existing.Id,
                link.Url,
                repairTitle,
                parent.PublishedAt,
                cleanedText,
                assetType,
                existing.ExtractionStatus,
                parentId,
                fetch.EntityTag ?? existing.EntityTag,
                fetch.LastModified ?? existing.LastModified,
                fetchedAt,
                cancellationToken,
                tracked,
                parent.PublicationBasis,
                parent.PublicationCaptureId);
            await PersistAssetLinkAsync(
                parentId,
                link,
                assetType,
                existing.ExtractionStatus,
                repaired.ContentHash,
                fetchedAt,
                cancellationToken);
            return new(
                0,
                repaired.Changed ? 1 : 0,
                repaired.Changed ? 0 : 1,
                1,
                existing.ExtractionStatus is "partial" or "failed" ? 1 : 0,
                existing.ExtractionStatus == "failed" ? 1 : 0,
                0,
                errors);
        }

        var hasText = fetch.Success && !string.IsNullOrWhiteSpace(fetch.Text);
        var status = hasText && !fetch.IsPartial ? "complete" : "partial";
        var title = string.IsNullOrWhiteSpace(link.Label)
            ? $"{parent.Title} — {assetType}"
            : $"{parent.Title} — {link.Label}";
        var text = hasText
            ? IsPdfDocument(fetch, link.Url) ? fetch.Text! : CleanFedText(fetch.Text!, title)
            : string.Empty;

        if (!hasText && fetch.ExtractionManifest is null)
        {
            status = "failed";
        }

        var persisted = false;
        var hasExtraction = hasText || fetch.ExtractionManifest is not null;
        if (hasExtraction)
        {
            var documentResult = await PersistDocumentAsync(
                assetId,
                link.Url,
                title,
                parent.PublishedAt,
                text,
                assetType,
                status,
                parentId,
                fetch.EntityTag,
                fetch.LastModified,
                fetchedAt,
                cancellationToken,
                tracked,
                parent.PublicationBasis,
                parent.PublicationCaptureId);
            persisted = documentResult.Changed;
        }

        if (!hasExtraction)
        {
            await _provenance.CompleteAttemptAsync(new(tracked.AttemptId, tracked.CaptureId, DateTimeOffset.UtcNow,
                "failed", fetch.Error ?? "NoExtractableText"), cancellationToken);
        }

        await PersistAssetLinkAsync(
            parentId,
            link,
            assetType,
            status,
            hasText ? ComputeHash(text) : string.Empty,
            fetchedAt,
            cancellationToken);

        if (!hasText || fetch.IsPartial)
        {
            await RecordErrorAsync(
                link.Url,
                "fetch-asset",
                fetch.Error ?? (fetch.IsPartial ? "PartialContent" : "NoExtractableText"),
                cancellationToken);
            errors.Add($"{link.Url}: {fetch.Error ?? status}");
        }

        return new(
            hasText && existing is null ? 1 : 0,
            persisted && existing is not null ? 1 : 0,
            hasText && !persisted && existing is not null ? 1 : 0,
            1,
            status == "complete" ? 0 : 1,
            status == "failed" ? 1 : 0,
            0,
            errors);
    }

    private async Task<IReadOnlyList<RssItem>> ReadFeedAsync(
        string feed,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(feed, UriKind.Absolute, out var feedUri)
            || feedUri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(feedUri.Host, "www.federalreserve.gov", StringComparison.OrdinalIgnoreCase)
            || !feedUri.AbsolutePath.StartsWith("/feeds/", StringComparison.OrdinalIgnoreCase)
            || !feedUri.AbsolutePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only official Federal Reserve RSS feed URLs are allowed");
        }

        var attemptId = await BeginTrackedAttemptAsync(feed, ExtractorVersion + ":rss", cancellationToken);
        var captureId = Guid.NewGuid().ToString("N");
        byte[]? bytes = null;
        var rawComplete = false;
        int? httpStatus = null;
        string? mediaType = null;
        string? entityTag = null;
        DateTimeOffset? lastModified = null;
        var captured = false;
        var capturedAt = DateTimeOffset.UtcNow;
        try
        {
            using var response = await http.GetAsync(feedUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            httpStatus = (int)response.StatusCode;
            mediaType = response.Content.Headers.ContentType?.MediaType;
            entityTag = response.Headers.ETag?.ToString();
            lastModified = response.Content.Headers.LastModified;
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > MaximumFeedBytes)
            {
                throw new InvalidDataException("Fed RSS response exceeds the size limit");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var boundedContent = new MemoryStream();
            var buffer = new byte[8192];
            int bytesRead;
            while ((bytesRead = await stream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if (boundedContent.Length + bytesRead > MaximumFeedBytes)
                {
                    bytes = boundedContent.ToArray();
                    throw new InvalidDataException("Fed RSS response exceeds the size limit");
                }

                await boundedContent.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
            }

            bytes = boundedContent.ToArray();
            rawComplete = response.StatusCode != HttpStatusCode.PartialContent
                && response.Content.Headers.ContentRange is null
                && (response.Content.Headers.ContentLength is not { } expected || expected == bytes.Length);
            capturedAt = DateTimeOffset.UtcNow;
            await _provenance.SaveCaptureAsync(new(captureId, feed, feed, capturedAt, httpStatus, mediaType,
                entityTag, lastModified, bytes, rawComplete, null), cancellationToken);
            await _ingestion.AttachCaptureAsync(attemptId, captureId, cancellationToken);
            captured = true;
            if (!rawComplete)
            {
                throw new InvalidDataException("Incomplete RSS response");
            }

            boundedContent.Position = 0;
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaximumFeedBytes
            };
            using var xmlReader = XmlReader.Create(boundedContent, settings);
            var document = XDocument.Load(xmlReader);
            var items = document.Descendants().Where(element => element.Name.LocalName is "item" or "entry")
                .Select(element => ParseItem(element) with
                {
                    CaptureId = captureId
                }).ToArray();
            await _provenance.CompleteAttemptAsync(new(attemptId, captureId, DateTimeOffset.UtcNow,
                "complete", null), cancellationToken);
            return items;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A started attempt without a result remains visible for interruption diagnosis.
            throw;
        }
        catch (Exception exception)
        {
            var error = exception.GetType().Name;
            if (!captured)
            {
                capturedAt = DateTimeOffset.UtcNow;
                await _provenance.SaveCaptureAsync(new(captureId, feed, feed, capturedAt, httpStatus, mediaType,
                    entityTag, lastModified, bytes, rawComplete, error), cancellationToken);
                await _ingestion.AttachCaptureAsync(attemptId, captureId, cancellationToken);
            }

            await _provenance.CompleteAttemptAsync(new(attemptId, captureId, DateTimeOffset.UtcNow,
                "failed", error), cancellationToken);
            throw;
        }
    }

    private static RssItem ParseItem(XElement element)
    {
        var linkElement = element.Elements().FirstOrDefault(child => child.Name.LocalName == "link");
        var link = linkElement?.Attribute("href")?.Value
            ?? linkElement?.Value
            ?? string.Empty;

        return new(
            ReadChild(element, "title"),
            link.Trim(),
            ReadChild(element, "description", "summary", "content"),
            ReadChild(element, "pubDate", "published", "updated", "date"));
    }

    private static string ReadChild(XElement element, params string[] names)
    {
        foreach (var name in names)
        {
            var child = element.Elements().FirstOrDefault(candidate =>
                string.Equals(candidate.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));
            if (child is not null)
            {
                return child.Value.Trim();
            }
        }

        return string.Empty;
    }

    private static bool TryNormalizeItem(RssItem item, out NormalizedItem normalized)
    {
        normalized = default!;

        if (!Uri.TryCreate(item.Link, UriKind.Absolute, out var sourceUri)
            || sourceUri.Scheme != Uri.UriSchemeHttps
            || sourceUri.Port != 443
            || !string.IsNullOrEmpty(sourceUri.UserInfo)
            || !(string.Equals(sourceUri.Host, "federalreserve.gov", StringComparison.OrdinalIgnoreCase)
                || sourceUri.Host.EndsWith(".federalreserve.gov", StringComparison.OrdinalIgnoreCase))
            || string.IsNullOrWhiteSpace(item.Title)
            || !DateTimeOffset.TryParse(
                item.Published,
                Invariant,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var publishedAt))
        {
            return false;
        }

        if (publishedAt > DateTimeOffset.UtcNow.AddMinutes(5))
        {
            return false;
        }

        var canonicalUri = new UriBuilder(sourceUri) { Fragment = string.Empty }.Uri;
        normalized = new(
            canonicalUri.AbsoluteUri,
            item.Title.Trim(),
            HtmlTextExtractor.ExtractText(item.Description),
            publishedAt.ToUniversalTime(), item.CaptureId, "feed-reported");
        return true;
    }

    private async Task<ExistingDocument?> FindExistingAsync(
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT id, text, content_hash, etag, last_modified,
                   extraction_status, document_type, parent_document_id,
                   published_at, first_available_at, extractor_version,
                   (SELECT v.document_id || ':extraction:' || v.id FROM document_current_extraction_refs r
                    JOIN document_extraction_versions v ON v.id=r.version_id WHERE r.document_id=historical_documents.id)
            FROM historical_documents
            WHERE provider = 'fed-rss' AND source_url = $url
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$url", sourceUrl);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new(
            reader.GetString(0),
            reader.IsDBNull(11) ? reader.GetString(1) : await new VerifiedDocumentContentReader(db.ConnectionString).ReadTextAsync(reader.GetString(11), cancellationToken),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : ParseTimestamp(reader.GetString(4)),
            reader.IsDBNull(5) ? "partial" : reader.GetString(5),
            reader.IsDBNull(6) ? "announcement" : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.GetString(8),
            reader.GetString(9),
            reader.GetString(10));
    }

    private async Task<IReadOnlyList<WebDocumentLink>> ReadStoredAssetsAsync(
        string parentId,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT asset_url, asset_label
            FROM historical_document_assets
            WHERE parent_document_id = $parent
            ORDER BY asset_url;
            """;
        command.Parameters.AddWithValue("$parent", parentId);
        var links = new List<WebDocumentLink>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            links.Add(new(reader.GetString(0), reader.GetString(1)));
        }

        return links;
    }

    private async Task<PersistResult> PersistDocumentAsync(
        string id,
        string sourceUrl,
        string title,
        DateTimeOffset publishedAt,
        string text,
        string documentType,
        string status,
        string? parentDocumentId,
        string? entityTag,
        DateTimeOffset? lastModified,
        DateTimeOffset retrievedAt,
        CancellationToken cancellationToken,
        TrackedDocumentFetch tracked,
        string publicationBasis,
        string? publicationCaptureId)
    {
        if (!IsPdfDocument(tracked.Fetch, sourceUrl))
        {
            text = string.Concat(text.Where(character => character != (char)0xFEFF));
        }
        var hash = ComputeHash(text);
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using (var pragma = db.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys=ON;";
            await pragma.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        var existing = await FindExistingAsync(db, transaction, sourceUrl, cancellationToken);
        var documentId = existing?.Id ?? id;
        var inserted = existing is null;
        var contentChanged = inserted
            || !string.Equals(existing!.ContentHash, hash, StringComparison.Ordinal);
        var metadataChanged = !inserted
            && (existing!.ExtractionStatus != status
                || existing.DocumentType != documentType
                || !string.Equals(existing.ParentDocumentId, parentDocumentId, StringComparison.Ordinal)
                || !string.Equals(existing.PublishedAt, publishedAt.ToString("O", Invariant), StringComparison.Ordinal)
                || !string.Equals(existing.FirstAvailableAt, publishedAt.ToString("O", Invariant), StringComparison.Ordinal)
                || !string.Equals(existing.ExtractorVersion, ExtractorVersion, StringComparison.Ordinal));
        var changed = contentChanged || metadataChanged;

        await using (var command = db.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO historical_documents(
                    id, provider, source_url, published_at, first_available_at,
                    discovered_at, text, publisher, verified, content_hash,
                    extraction_status, document_type, extractor_version,
                    retrieved_at, parent_document_id, etag, last_modified)
                VALUES(
                    $id, 'fed-rss', $url, $published, $available,
                    $discovered, $text, 'Board of Governors of the Federal Reserve System', 0,
                    $hash, $status, $type, $extractor, $retrieved, $parent, $etag, $modified)
                ON CONFLICT(id) DO UPDATE SET
                    published_at = excluded.published_at,
                    first_available_at = excluded.first_available_at,
                    text = excluded.text,
                    content_hash = excluded.content_hash,
                    extraction_status = excluded.extraction_status,
                    document_type = excluded.document_type,
                    extractor_version = excluded.extractor_version,
                    retrieved_at = excluded.retrieved_at,
                    parent_document_id = COALESCE(excluded.parent_document_id, historical_documents.parent_document_id),
                    etag = excluded.etag,
                    last_modified = excluded.last_modified;
                """;
            command.Parameters.AddWithValue("$id", documentId);
            command.Parameters.AddWithValue("$url", sourceUrl);
            command.Parameters.AddWithValue("$published", publishedAt.ToString("O", Invariant));
            command.Parameters.AddWithValue("$available", publishedAt.ToString("O", Invariant));
            command.Parameters.AddWithValue("$discovered", retrievedAt.ToString("O", Invariant));
            command.Parameters.AddWithValue("$text", text);
            command.Parameters.AddWithValue("$hash", hash);
            command.Parameters.AddWithValue("$status", status);
            command.Parameters.AddWithValue("$type", documentType);
            command.Parameters.AddWithValue("$extractor", ExtractorVersion);
            command.Parameters.AddWithValue("$retrieved", retrievedAt.ToString("O", Invariant));
            command.Parameters.AddWithValue("$parent", (object?)parentDocumentId ?? DBNull.Value);
            command.Parameters.AddWithValue("$etag", (object?)entityTag ?? DBNull.Value);
            command.Parameters.AddWithValue("$modified", (object?)lastModified?.ToString("O", Invariant) ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var availabilityBasis = tracked.Fetch.NotModified ? "cached-reprocessing"
            : !tracked.Fetch.Success ? "rss-fallback"
            : tracked.Fetch.RawBytes is null ? "text-only-fetch" : "live-capture";
        var versionId = await DocumentVersionWriter.AppendAsync(db, transaction, documentId, sourceUrl, publishedAt,
            retrievedAt, text, documentType, status, ExtractorVersion, tracked.CaptureId, tracked.AttemptId,
            availabilityBasis, publicationBasis, publicationCaptureId, cancellationToken, storageOptions: textStorageOptions, extractionManifest: tracked.Fetch.ExtractionManifest);
        await SqliteDocumentProvenanceStore.CompleteInTransactionAsync(db, transaction,
            new(tracked.AttemptId, tracked.CaptureId, DateTimeOffset.UtcNow,
                tracked.Fetch.NotModified ? "not_modified" : status, tracked.Fetch.Error, versionId), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new(documentId, inserted, changed, hash);
    }

    private static async Task<ExistingDocument?> FindExistingAsync(
        SqliteConnection db,
        SqliteTransaction transaction,
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, text, content_hash, etag, last_modified,
                   extraction_status, document_type, parent_document_id,
                   published_at, first_available_at, extractor_version,
                   (SELECT v.document_id || ':extraction:' || v.id FROM document_current_extraction_refs r
                    JOIN document_extraction_versions v ON v.id=r.version_id WHERE r.document_id=historical_documents.id)
            FROM historical_documents
            WHERE provider = 'fed-rss' AND source_url = $url
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$url", sourceUrl);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new(
            reader.GetString(0),
            reader.IsDBNull(11) ? reader.GetString(1) : await new VerifiedDocumentContentReader(db.ConnectionString).ReadTextAsync(reader.GetString(11), cancellationToken),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : ParseTimestamp(reader.GetString(4)),
            reader.IsDBNull(5) ? "partial" : reader.GetString(5),
            reader.IsDBNull(6) ? "announcement" : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.GetString(8),
            reader.GetString(9),
            reader.GetString(10));
    }

    private async Task PersistAssetLinkAsync(
        string parentId,
        WebDocumentLink link,
        string assetType,
        string status,
        string contentHash,
        DateTimeOffset retrievedAt,
        CancellationToken cancellationToken)
    {
        // Asset relationship status has a narrower domain than document extraction status.
        // A landing-page-only document is an incomplete asset extraction, so persist it as partial.
        var assetStatus = status switch
        {
            "pending" => "pending",
            "complete" => "complete",
            "partial" or "landing_page_only" => "partial",
            "failed" => "failed",
            _ => "partial"
        };

        // The asset table stores parent-to-asset relationships. The same asset URL may be
        // linked by multiple Fed pages, so its relation key must include both dimensions.
        var id = CreateDocumentId($"{parentId}\\n{link.Url}");
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using (var pragma = db.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys=ON;";
            await pragma.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO historical_document_assets(
                id, parent_document_id, asset_url, asset_label, asset_type,
                extraction_status, content_hash, discovered_at, retrieved_at)
            VALUES($id, $parent, $url, $label, $type, $status, $hash, $discovered, $retrieved)
            ON CONFLICT(parent_document_id, asset_url) DO UPDATE SET
                asset_label = excluded.asset_label,
                asset_type = excluded.asset_type,
                extraction_status = excluded.extraction_status,
                content_hash = excluded.content_hash,
                retrieved_at = excluded.retrieved_at;
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$parent", parentId);
        command.Parameters.AddWithValue("$url", link.Url);
        command.Parameters.AddWithValue("$label", link.Label);
        command.Parameters.AddWithValue("$type", assetType);
        command.Parameters.AddWithValue("$status", assetStatus);
        command.Parameters.AddWithValue("$hash", contentHash);
        command.Parameters.AddWithValue("$discovered", retrievedAt.ToString("O", Invariant));
        command.Parameters.AddWithValue("$retrieved", retrievedAt.ToString("O", Invariant));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task UpdateFetchMetadataAsync(
        string id,
        string? entityTag,
        DateTimeOffset? lastModified,
        DateTimeOffset checkedAt,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            UPDATE historical_documents
            SET etag = COALESCE($etag, etag),
                last_modified = COALESCE($modified, last_modified),
                retrieved_at = $retrieved
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$etag", (object?)entityTag ?? DBNull.Value);
        command.Parameters.AddWithValue("$modified", (object?)lastModified?.ToString("O", Invariant) ?? DBNull.Value);
        command.Parameters.AddWithValue("$retrieved", checkedAt.ToString("O", Invariant));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task UpdateExtractionStatusAsync(
        string id,
        string status,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "UPDATE historical_documents SET extraction_status = $status WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$status", status);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task RecordErrorAsync(
        string sourceUrl,
        string stage,
        Exception exception,
        CancellationToken cancellationToken)
    {
        await RecordErrorAsync(
            sourceUrl,
            stage,
            $"{exception.GetType().Name}: {exception.Message}",
            cancellationToken);
    }

    private async Task RecordErrorAsync(
        string sourceUrl,
        string stage,
        string error,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO historical_document_ingestion_errors(
                id, provider, source_url, stage, error_type, error_message, occurred_at)
            VALUES($id, 'fed-rss', $url, $stage, $type, $message, $at);
            """;
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$url", sourceUrl);
        command.Parameters.AddWithValue("$stage", stage);
        command.Parameters.AddWithValue("$type", error.Split(':', 2)[0]);
        command.Parameters.AddWithValue("$message", error[..Math.Min(error.Length, 1000)]);
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O", Invariant));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static IReadOnlyList<WebDocumentLink> GetPrimaryAssetLinks(
        IReadOnlyList<WebDocumentLink> links,
        string documentType)
    {
        if (documentType is not ("minutes" or "projections"))
        {
            return Array.Empty<WebDocumentLink>();
        }

        var candidates = links
            .Where(link =>
            {
                var target = $"{link.Label} {link.Url}";
                return documentType == "minutes"
                    ? target.Contains("minutes", StringComparison.OrdinalIgnoreCase)
                        || target.Contains("attachment", StringComparison.OrdinalIgnoreCase)
                        || link.Url.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
                    : target.Contains("projection", StringComparison.OrdinalIgnoreCase)
                        || target.Contains("accessible", StringComparison.OrdinalIgnoreCase)
                        || link.Url.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            })
            .DistinctBy(link => link.Url, StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToArray();

        return candidates;
    }

    private static bool IsPdfDocument(WebDocumentFetchResult fetch, string url) =>
        fetch.ExtractionManifest?.Format == "pdf" || fetch.MediaType == "application/pdf"
        || new Uri(url).AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    private static string GetDocumentType(
        NormalizedItem item,
        bool isAsset,
        string? assetLabel)
    {
        var value = $"{assetLabel} {item.Title} {item.SourceUrl}".ToLowerInvariant();
        if (!isAsset && item.SourceUrl.Contains("/newsevents/speech/", StringComparison.OrdinalIgnoreCase))
        {
            return "speech";
        }

        if (value.Contains("projection", StringComparison.Ordinal))
        {
            return "projections";
        }

        if (value.Contains("minutes", StringComparison.Ordinal))
        {
            return "minutes";
        }

        if (value.Contains("statement", StringComparison.Ordinal))
        {
            return "policy_statement";
        }

        return isAsset ? "attachment" : "announcement";
    }

    private static string BuildRssFallback(NormalizedItem item)
    {
        var description = string.IsNullOrWhiteSpace(item.Description)
            ? "Full text could not be fetched."
            : item.Description;
        return $"{item.Title}\n{description}";
    }

    private static string CleanFedText(string value, string title)
    {
        const string javascriptNotice = "Please enable JavaScript if it is disabled in your browser or access the information through the links provided below.";
        var text = string.Concat(value.Where(character => character != (char)0xFEFF));
        var noticeIndex = text.IndexOf(javascriptNotice, StringComparison.OrdinalIgnoreCase);
        if (noticeIndex >= 0)
        {
            text = $"{title}\n{text[(noticeIndex + javascriptNotice.Length)..]}";
        }

        text = text.Replace("Share --> --> --> --> --> -->", " ", StringComparison.OrdinalIgnoreCase)
            .Replace("-->", " ", StringComparison.Ordinal)
            .Replace("Watch Live", " ", StringComparison.OrdinalIgnoreCase);

        var lines = text
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .Where(line => line.Length > 0);
        var cleanedLines = new List<string>();
        var skipLastUpdateValue = false;
        foreach (var line in lines)
        {
            if (skipLastUpdateValue)
            {
                skipLastUpdateValue = false;
                continue;
            }

            if (IsFedBoilerplateLine(line))
            {
                skipLastUpdateValue = string.Equals(line, "Last Update:", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            cleanedLines.Add(line);
        }

        var cleanedText = string.Join("\n", cleanedLines);
        return string.Concat(cleanedText.Where(character => character != (char)0xFEFF)).Trim();
    }

    private static bool IsFedBoilerplateLine(string line)
    {
        return line.Equals("Skip to main content", StringComparison.OrdinalIgnoreCase)
            || line.Equals("An official website of the United States Government", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Official websites use .gov", StringComparison.OrdinalIgnoreCase)
            || line.Equals("A .gov website belongs to an official government organization in the United States.", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Secure .gov websites use HTTPS", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("A lock ( Lock Locked padlock icon )", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Back to Home", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Board of Governors of the Federal Reserve System", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Stay Connected", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Federal Reserve Facebook Page", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Federal Reserve Instagram Page", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Federal Reserve YouTube Page", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Federal Reserve Flickr Page", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Federal Reserve LinkedIn Page", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Federal Reserve Threads Page", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Federal Reserve X Page", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Federal Reserve Bluesky Page", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Subscribe to RSS", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Subscribe to Email", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Recent Postings", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Calendar", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Publications", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Site Map", StringComparison.OrdinalIgnoreCase)
            || line.Equals("A-Z index", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Careers", StringComparison.OrdinalIgnoreCase)
            || line.Equals("FAQs", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Videos", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Contact", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Search", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Advanced", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Toggle Dropdown Menu", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Sections", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Search Submit Button", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Home", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Monetary Policy", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Meeting calendars and information", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Back to Top", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Last Update:", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("For media inquiries", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Share", StringComparison.OrdinalIgnoreCase)
            || line.Equals("Media Inquiries", StringComparison.OrdinalIgnoreCase);
    }

    private static string ComputeHash(string text)
    {
        return ContentFingerprint.ComputeSha256Hex(text);
    }

    private static string CreateDocumentId(string sourceUrl)
    {
        var digest = ComputeHash(sourceUrl);
        return "fed-rss:" + digest;
    }

    private static DateTimeOffset? ParseTimestamp(string? value)
    {
        return DateTimeOffset.TryParse(
            value,
            Invariant,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    private sealed record ExistingDocument(
        string Id,
        string Text,
        string ContentHash,
        string? EntityTag,
        DateTimeOffset? LastModified,
        string ExtractionStatus,
        string DocumentType,
        string? ParentDocumentId,
        string PublishedAt,
        string FirstAvailableAt,
        string ExtractorVersion);

    private sealed record PersistResult(string Id, bool Inserted, bool Changed, string ContentHash);

    private sealed record ItemSyncResult(
        int NewDocuments,
        int RefreshedDocuments,
        int UnchangedDocuments,
        int LinkedDocuments,
        int PartialDocuments,
        int FailedDocuments,
        int SkippedItems,
        IReadOnlyList<string> Errors);

    private sealed record RssItem(string Title, string Link, string Description, string Published, string? CaptureId = null);

    private sealed record TrackedDocumentFetch(string AttemptId, string CaptureId, DateTimeOffset CapturedAt, WebDocumentFetchResult Fetch);

    private sealed record NormalizedItem(
        string SourceUrl,
        string Title,
        string Description,
        DateTimeOffset PublishedAt,
        string? PublicationCaptureId = null,
        string PublicationBasis = "archive-or-url-inferred");
}

