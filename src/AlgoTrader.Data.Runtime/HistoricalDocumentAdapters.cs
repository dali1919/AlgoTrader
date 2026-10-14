using System.Globalization;
using System.IO.Compression;
using System.Text;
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
            int count = 0, skipped = 0, days = 0;
            for (var day = request.From; day <= request.To; day = day.AddDays(1))
            {
                cancellationToken.ThrowIfCancellationRequested();
                days++;
                var input = await _fetcher.FetchAsync(runId, "gdelt-archive",
                    $"https://data.gdeltproject.org/events/{day:yyyyMMdd}.export.CSV.zip",
                    JsonSerializer.Serialize(request), GdeltExtractor, cancellationToken);
                try
                {
                    var result = await ProcessGdeltAsync(input, request.MaxRowsPerDay, cancellationToken);
                    count += result.Imported;
                    skipped += result.Skipped;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    await RejectAsync(input, GetRejectionReason(exception), cancellationToken);
                    logger.LogWarning(exception, "GDELT daily archive failed {Day}", day);
                    errors.Add($"{day:yyyy-MM-dd}: {exception.GetType().Name}");
                }
            }
            await _ingestion.FinishRunAsync(runId, cancellationToken);
            return new(days, count, skipped, errors.ToArray(), runId);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal async Task<ArchiveImportResult> ProcessGdeltAsync(DocumentArchiveInput input, int maximumRows, CancellationToken cancellationToken)
    {
        RequireComplete(input);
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
        string? line;
        while (ordinal < maximumRows && (line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            ordinal++;
            if (line.Length > 50000)
            {
                throw new InvalidDataException("GDELT row exceeds character limit");
            }
            var rowItem = await _ingestion.BeginItemAsync(runId, "gdelt-row", input.Capture.SourceUrl,
                JsonSerializer.Serialize(new
                {
                    Ordinal = ordinal,
                    RawLine = line
                }), cancellationToken, input.ItemId);
            await _ingestion.AttachCaptureAsync(rowItem, input.Capture.Id, cancellationToken);
            var columns = line.Split('\t');
            // Daily Updates use the 58-field GDELT 1.0 layout, not the 61-field GDELT 2.0 layout.
            if (columns.Length != 58 || string.IsNullOrWhiteSpace(columns[0])
                || !DateTime.TryParseExact(columns[56], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var added)
                || !DateTime.TryParseExact(columns[1], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var eventDay)
                || !Uri.TryCreate(columns[57], UriKind.Absolute, out var source) || source.Scheme is not ("https" or "http")
                || source.UserInfo.Length != 0 || eventDay.Date > added.Date)
            {
                skipped++;
                await _ingestion.CompleteItemAsync(rowItem, "quarantined", "InvalidGdeltRow", cancellationToken);
                continue;
            }
            // Day-granularity DATEADDED is conservatively bounded at the end of that day.
            var availableAt = new DateTimeOffset(added.Date.AddDays(1).AddTicks(-1), TimeSpan.Zero);
            var text = $"actor1:{columns[6]} actor2:{columns[16]} event_code:{columns[26]} goldstein:{columns[30]} mentions:{columns[31]} tone:{columns[34]}";
            try
            {
                imported += await projection.SaveAsync(input with
                {
                    ItemId = rowItem
                }, columns[0], "gdelt-events",
                    source.AbsoluteUri, availableAt, text[..Math.Min(text.Length, 4000)], "GDELT", GdeltExtractor, true, cancellationToken, gdeltRawLine: line);
            }
            catch (InvalidDataException exception)
            {
                skipped++;
                await _ingestion.CompleteItemAsync(rowItem, "quarantined", exception.Message, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The projection transaction rolled back, but the retained row must not remain pending.
                await _ingestion.CompleteItemAsync(rowItem, "quarantined", GetRejectionReason(exception), cancellationToken);
                throw;
            }
        }
        var capped = ordinal == maximumRows && await reader.ReadLineAsync(cancellationToken) is not null;
        await CompleteAsync(input, capped ? "capped" : "accepted", capped ? "MaxRowsReached" : null, cancellationToken);
        return new(1, imported, skipped, [], runId);
    }

    public Task<CrawlCapture[]> FindCommonCrawlCapturesAsync(CrawlLookupRequest request, CancellationToken cancellationToken) =>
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
