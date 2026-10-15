using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public sealed class HistoricalDocumentAdapters(HttpClient http, IDocumentCollectionStore documents, ILogger<HistoricalDocumentAdapters> logger)
{
    internal const string GdeltExtractor = "gdelt-v1-journal-v3";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly AlgoTrader.Application.Ports.IDocumentIngestionStore _ingestion = documents.Ingestion;
    private readonly DocumentArchiveFetcher _fetcher = new(http, documents.Provenance, documents.Ingestion);

    public Task InitializeAsync(CancellationToken cancellationToken) => documents.InitializeAsync(cancellationToken);

    public async Task<ArchiveImportResult> ImportGdeltDailyAsync(ArchiveImportRequest request, CancellationToken cancellationToken)
    {
        if (request.To < request.From || request.MaxDays is < 1 or > 31 || request.MaxRowsPerDay is < 1 or > 100000
            || request.From < new DateOnly(2013, 4, 1) || request.To > DateOnly.FromDateTime(DateTime.UtcNow)
            || request.To.DayNumber - request.From.DayNumber + 1 > request.MaxDays)
        {
            throw new ArgumentException("Invalid GDELT daily archive bounds");
        }
        if (!await _gate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("Archive import already running");
        }
        try
        {
            var runId = await _ingestion.BeginRunAsync("gdelt", "daily", JsonSerializer.Serialize(request), cancellationToken);
            var errors = new List<string>();
            var progress = new List<ArchiveDayProgress>();
            int count = 0, skipped = 0, days = 0;
            for (var day = request.From; day <= request.To; day = day.AddDays(1))
            {
                cancellationToken.ThrowIfCancellationRequested();
                days++;
                var url = $"https://data.gdeltproject.org/events/{day:yyyyMMdd}.export.CSV.zip";
                var work = await documents.Progress.ClaimAsync(GdeltExtractor + "|" + url, cancellationToken);
                if (work is null)
                {
                    errors.Add($"{day:yyyy-MM-dd}: ArchiveAlreadyRunning");
                    progress.Add(new(day, null, 0, 0, false));
                    continue;
                }
                DocumentArchiveInput? input = null;
                try
                {
                    var retained = work.CaptureId is null ? null : await documents.Provenance.GetCaptureAsync(work.CaptureId, cancellationToken);
                    if (retained is not null && !request.RefreshArchive)
                    {
                        var attempt = await documents.Provenance.BeginAttemptAsync(url, GdeltExtractor, DateTimeOffset.UtcNow, cancellationToken);
                        var item = await _ingestion.BeginItemAsync(runId, "gdelt-archive", url, JsonSerializer.Serialize(request), cancellationToken, id: attempt);
                        await _ingestion.AttachCaptureAsync(item, retained.Id, cancellationToken);
                        input = new(item, attempt, retained);
                    }
                    else
                    {
                        input = await _fetcher.FetchAsync(runId, "gdelt-archive", url,
                            JsonSerializer.Serialize(request), GdeltExtractor, cancellationToken);
                        RequireComplete(input);
                        var changed = retained is null || !SHA256.HashData(retained.RawBytes!).SequenceEqual(SHA256.HashData(input.Capture.RawBytes!));
                        work = await documents.Progress.AttachCaptureAsync(work, input.Capture.Id, changed, cancellationToken);
                    }
                    var result = await ProcessGdeltAsync(input, request.MaxRowsPerDay, cancellationToken, work, day);
                    count += result.Imported;
                    skipped += result.Skipped;
                    errors.AddRange(result.Errors.Select(error => $"{day:yyyy-MM-dd}: {error}"));
                    progress.AddRange(result.Progress ?? []);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    if (input is not null && (await _ingestion.GetItemAsync(input.ItemId, cancellationToken))?.Status == "pending")
                    {
                        await RejectAsync(input, GetRejectionReason(exception), cancellationToken);
                    }
                    logger.LogWarning(exception, "GDELT daily archive failed {Day}", day);
                    errors.Add($"{day:yyyy-MM-dd}: {exception.GetType().Name}");
                    progress.Add(new(day, work.CaptureId, work.NextRow, work.Rejected, false));
                }
                finally
                {
                    await documents.Progress.ReleaseAsync(work, CancellationToken.None);
                }
            }
            await _ingestion.FinishRunAsync(runId, cancellationToken);
            var complete = errors.Count == 0 && progress.All(day => day.Complete);
            var usability = !complete || progress.Any(day => day.Rejected > 0) ? "partial" : "complete";
            var retrieval = complete ? "complete" : "partial";
            if (complete && progress.All(day => day.NextRow == 0))
            {
                retrieval = "empty";
            }
            return new(days, count, skipped, errors.ToArray(), runId, progress.ToArray(), retrieval, usability);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal async Task<ArchiveImportResult> ProcessGdeltAsync(DocumentArchiveInput input, int maximumRows, CancellationToken cancellationToken, ArchiveWork? work = null, DateOnly day = default)
    {
        RequireComplete(input);
        if (work?.Complete == true)
        {
            await CompleteAsync(input, "accepted", null, cancellationToken);
            var completedRun = (await _ingestion.GetItemAsync(input.ItemId, cancellationToken))!.RunId;
            return new(1, 0, 0, [], completedRun, [new(day, input.Capture.Id, work.NextRow, work.Rejected, true)],
                work.NextRow == 0 ? "empty" : "complete", work.Rejected == 0 ? "complete" : "partial");
        }
        using var bytes = new MemoryStream(input.Capture.RawBytes!);
        using var zip = new ZipArchive(bytes, ZipArchiveMode.Read);
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".CSV", StringComparison.OrdinalIgnoreCase));
        if (entry is null || entry.Length > 400_000_000)
        {
            throw new InvalidDataException("Missing or oversized GDELT CSV");
        }
        await using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var runId = (await _ingestion.GetItemAsync(input.ItemId, cancellationToken))!.RunId;
        var projection = documents.Projection;
        int imported = 0, skipped = 0, ordinal = 0;
        var firstRow = work?.NextRow ?? 0;
        while (ordinal < firstRow)
        {
            if (await reader.ReadLineAsync(cancellationToken) is null)
            {
                throw new InvalidDataException("Archive is shorter than its durable cursor");
            }
            ordinal++;
        }
        string? failure = null;
        string? line;
        while (ordinal - firstRow < maximumRows && (line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            ordinal++;
            var rowItem = await _ingestion.BeginItemAsync(runId, "gdelt-row", input.Capture.SourceUrl,
                JsonSerializer.Serialize(new
                {
                    Ordinal = ordinal,
                    RawLine = line.Length <= 50000 ? line : null,
                    Length = line.Length,
                    Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(line)))
                }), cancellationToken, input.ItemId);
            await _ingestion.AttachCaptureAsync(rowItem, input.Capture.Id, cancellationToken);
            var columns = line.Split('\t');
            // Daily Updates use the 58-field GDELT 1.0 layout, not the 61-field GDELT 2.0 layout.
            if (line.Length > 50000 || columns.Length != 58 || string.IsNullOrWhiteSpace(columns[0])
                || !DateTime.TryParseExact(columns[56], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var added)
                || !DateTime.TryParseExact(columns[1], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var eventDay)
                || !Uri.TryCreate(columns[57], UriKind.Absolute, out var source) || source.Scheme is not ("https" or "http")
                || source.UserInfo.Length != 0 || eventDay.Date > added.Date || added.Date > DateTime.UtcNow.Date)
            {
                skipped++;
                await _ingestion.CompleteItemAsync(rowItem, "quarantined", "InvalidGdeltRow", cancellationToken);
                if (work is not null)
                {
                    work = await documents.Progress.AdvanceAsync(work, ordinal, work.Rejected + 1, false, cancellationToken);
                }
                continue;
            }
            // Day-granularity DATEADDED is conservatively bounded at the end of that day.
            var availableAt = new DateTimeOffset(added.Date.AddDays(1).AddTicks(-1), TimeSpan.Zero);
            var text = $"actor1:{columns[6]} actor2:{columns[16]} event_code:{columns[26]} goldstein:{columns[30]} mentions:{columns[31]} tone:{columns[34]}";
            var rejected = false;
            try
            {
                imported += await projection.SaveAsync(input with
                {
                    ItemId = rowItem
                }, columns[0], "gdelt-events",
                    source.AbsoluteUri, availableAt, text[..Math.Min(text.Length, 4000)], "GDELT", GdeltExtractor, true, cancellationToken, gdeltRawLine: line);
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
            {
                skipped++;
                rejected = true;
                await _ingestion.CompleteItemAsync(rowItem, "quarantined", exception.Message, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The projection transaction rolled back, but the retained row must not remain pending.
                failure = GetRejectionReason(exception);
                await _ingestion.CompleteItemAsync(rowItem, "quarantined", failure, cancellationToken);
                ordinal--;
                break;
            }
            if (work is not null)
            {
                work = await documents.Progress.AdvanceAsync(work, ordinal, work.Rejected + (rejected ? 1 : 0), false, cancellationToken);
            }
        }
        var capped = failure is not null || ordinal - firstRow == maximumRows && await reader.ReadLineAsync(cancellationToken) is not null;
        await CompleteAsync(input, failure is not null ? "quarantined" : capped ? "capped" : "accepted", failure ?? (capped ? "MaxRowsReached" : null), cancellationToken);
        if (work is not null)
        {
            work = await documents.Progress.AdvanceAsync(work, ordinal, work.Rejected, !capped, cancellationToken);
        }
        return new(1, imported, skipped, failure is null ? [] : [failure], runId, [new(day, input.Capture.Id, ordinal, work?.Rejected ?? skipped, !capped)],
            capped ? "partial" : "complete", capped || (work?.Rejected ?? skipped) > 0 ? "partial" : "complete");
    }

    public Task<CrawlLookupResult> FindCommonCrawlCapturesAsync(CrawlLookupRequest request, CancellationToken cancellationToken) =>
        new CommonCrawlIndexImporter(http, documents).FindAsync(request, cancellationToken);

    internal Task CompleteAsync(DocumentArchiveInput input, string status, string? reason, CancellationToken cancellationToken) => documents.CompleteArchiveAsync(input, status, reason, cancellationToken);

    internal Task RejectAsync(DocumentArchiveInput input, string reason, CancellationToken cancellationToken) =>
        CompleteAsync(input, "quarantined", reason, cancellationToken);

    internal static string GetRejectionReason(Exception exception)
    {
        var reason = exception is InvalidDataException ? exception.Message : exception.GetType().Name;
        return reason[..Math.Min(reason.Length, 4000)];
    }

    internal static void RequireComplete(DocumentArchiveInput input)
    {
        if (!input.Capture.RawComplete || input.Capture.RawBytes is null || input.Capture.Error is not null)
        {
            throw new InvalidDataException(input.Capture.Error ?? "Capture has no complete raw body");
        }
    }

    public Task<ResearchDocument[]> ReadDocumentsAsync(DateTimeOffset asOf, int limit, CancellationToken cancellationToken) => documents.ReadDocumentsAsync(asOf, limit, cancellationToken);
}
