using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SecCorporateReportImporter(HttpClient http, ISecReportPersistence persistence, SecSourceOptions options) : ISecReportImporter
{
    private static readonly SemaphoreSlim ImportGate = new(1, 1);
    private readonly IDocumentIngestionStore _journal = persistence.Ingestion;
    private readonly IDocumentProvenanceStore _provenance = persistence.Provenance;
    private readonly DocumentArchiveFetcher _fetcher = new(http, persistence.Provenance, persistence.Ingestion);
    private const string Coverage = "SEC recent submissions only; 10-K/10-Q/20-F/40-F and amendments; no global issuer coverage";

    public async Task<CorporateImportResult> ImportAsync(string cik, CancellationToken cancellationToken)
    {
        if (!Regex.IsMatch(cik, "^[0-9]{10}$") || options.MaximumReports is < 1 or > 25
            || string.IsNullOrWhiteSpace(options.ContactUserAgent) || !options.ContactUserAgent.Contains('@')
            || options.ContactUserAgent.Any(char.IsControl) || options.ContactUserAgent.Length > 500)
        {
            throw new ArgumentException("SEC import requires a ten-digit CIK, bounded report count and configured contact User-Agent.");
        }
        await ImportGate.WaitAsync(cancellationToken);
        try
        {
            http.DefaultRequestHeaders.UserAgent.Clear();
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", options.ContactUserAgent);
            var run = await _journal.BeginRunAsync("SEC", "recent-official-reports", JsonSerializer.Serialize(new
            {
                Cik = cik,
                options.MaximumReports
            }), cancellationToken);
            var reports = new List<CorporateReportSource>();
            var errors = new List<string>();
            try
            {
                var submissions = await FetchJsonAsync(run, "https://data.sec.gov/submissions/CIK" + cik + ".json",
                    json => SecSubmissionsParser.Parse(json, cik, options.MaximumReports), cancellationToken);
                if (submissions.Value.Length > 0)
                {
                    var facts = await FetchJsonAsync(run, "https://data.sec.gov/api/xbrl/companyfacts/CIK" + cik + ".json",
                        json => submissions.Value.ToDictionary(report => report.Accession, report => SecCompanyFactsParser.Parse(json, cik, report.Accession)), cancellationToken);
                    var previous = await persistence.ReadReportsAsync("sec:" + cik, DateTimeOffset.UtcNow, "HistoricalReconstruction", cancellationToken);
                    foreach (var filing in submissions.Value)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var financialFacts = facts.Value[filing.Accession];
                        var cached = previous.FirstOrDefault(report => report.Accession == filing.Accession && report.Form == filing.Form
                            && report.PublishedAtUtc == filing.PublishedAtUtc && report.Status == "complete"
                            && JsonSerializer.Serialize(report.Facts) == JsonSerializer.Serialize(financialFacts));
                        if (cached is not null)
                        {
                            await using var verifiedText = await persistence.Content.OpenFullTextUtf8Async(cached.TextVersionId, cancellationToken);
                            await verifiedText.CopyToAsync(Stream.Null, cancellationToken);
                            reports.Add(cached);
                            continue;
                        }
                        DocumentArchiveInput? input = null;
                        string? projectionItem = null;
                        var filingSaved = false;
                        try
                        {
                            input = await FetchAsync(run, filing.PrimaryUrl, cancellationToken);
                            string text;
                            DocumentExtractionManifest manifest;
                            try
                            {
                                if (input.Capture.MediaType == "application/pdf" || filing.PrimaryUrl.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                                {
                                    (text, manifest) = await new PdfTextExtraction().ExtractAsync(input.Capture.RawBytes!, cancellationToken);
                                }
                                else if (input.Capture.MediaType is "text/html" or "application/xhtml+xml")
                                {
                                    text = ArticleHtmlTextExtractor.ExtractText(new UTF8Encoding(false, true).GetString(input.Capture.RawBytes!));
                                    manifest = new("html", true, null, null, 0, 0, false, ContentFingerprint.ComputeSha256Hex("sec-full-html-v1"), []);
                                }
                                else
                                {
                                    throw new InvalidDataException("UnsupportedOfficialReportMedia");
                                }
                            }
                            catch (Exception exception) when (exception is not OperationCanceledException)
                            {
                                await RejectAsync(input, exception.GetType().Name, cancellationToken);
                                throw;
                            }
                            var textComplete = !string.IsNullOrWhiteSpace(text) && !manifest.Truncated && manifest.OcrPendingPages == 0 && manifest.FailedPages == 0;
                            var version = await persistence.SaveFilingAsync(input, filing, text, manifest,
                                textComplete ? "complete" : "partial", cancellationToken);
                            filingSaved = true;
                            var status = textComplete && financialFacts.Length > 0 ? "complete" : "partial";
                            var id = ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(new
                            {
                                Cik = cik,
                                filing.Accession,
                                filing.Form,
                                filing.PublishedAtUtc,
                                TextVersion = version,
                                Facts = financialFacts
                            }));
                            projectionItem = await _journal.BeginItemAsync(run, "sec-report-projection", filing.PrimaryUrl,
                                JsonSerializer.Serialize(new
                                {
                                    TextVersion = version,
                                    FactsCapture = facts.Input.Capture.Id,
                                    SubmissionsCapture = submissions.Input.Capture.Id
                                }), cancellationToken);
                            await _journal.AttachCaptureAsync(projectionItem, input.Capture.Id, cancellationToken);
                            await persistence.SaveReportAsync(new(id, "sec:" + cik, filing.Accession, filing.Form, filing.PublishedAtUtc,
                                DateTimeOffset.UtcNow, version, status, facts.Input.Capture.Id, financialFacts, submissions.Input.Capture.Id), cancellationToken);
                            await _journal.CompleteItemAsync(projectionItem, "accepted", null, cancellationToken);
                            reports.Add((await persistence.ReadReportsAsync("sec:" + cik, DateTimeOffset.UtcNow, "StrictObservedAsOf", cancellationToken)).Single(report => report.Id == id));
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            if (projectionItem is not null)
                            {
                                await _journal.CompleteItemAsync(projectionItem, "quarantined", "ReportPersistence:" + exception.GetType().Name, cancellationToken);
                            }
                            else if (input is not null && !filingSaved)
                            {
                                var item = await _journal.GetItemAsync(input.ItemId, cancellationToken);
                                if (item?.Status == "pending")
                                {
                                    await RejectAsync(input, exception.GetType().Name, cancellationToken);
                                }
                            }
                            errors.Add(filing.Accession + ":" + exception.GetType().Name);
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                errors.Add("SEC:" + exception.GetType().Name);
            }
            await _journal.FinishRunAsync(run, cancellationToken);
            return new(run, reports.ToArray(), errors.ToArray(), Coverage);
        }
        finally
        {
            ImportGate.Release();
        }
    }

    private async Task<(DocumentArchiveInput Input, T Value)> FetchJsonAsync<T>(string run, string url, Func<string, T> parse, CancellationToken cancellationToken)
    {
        var input = await FetchAsync(run, url, cancellationToken);
        try
        {
            if (input.Capture.MediaType != "application/json")
            {
                throw new InvalidDataException("UnsupportedSecJsonMedia");
            }
            var value = parse(new UTF8Encoding(false, true).GetString(input.Capture.RawBytes!));
            await _provenance.CompleteAttemptAsync(new(input.AttemptId, input.Capture.Id, DateTimeOffset.UtcNow, "complete", null), cancellationToken);
            await _journal.CompleteItemAsync(input.ItemId, "accepted", null, cancellationToken);
            return (input, value);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RejectAsync(input, exception.GetType().Name, cancellationToken);
            throw;
        }
    }

    private async Task<DocumentArchiveInput> FetchAsync(string run, string url, CancellationToken cancellationToken)
    {
        // One process-wide import gate and a delay before every request keep SEC traffic below 10 requests/second.
        await Task.Delay(TimeSpan.FromMilliseconds(150), cancellationToken);
        var input = await _fetcher.FetchAsync(run, "sec-official-source", url, "{}", "sec-full-v1", cancellationToken);
        if (input.Capture is not { RawComplete: true, RawBytes: not null, Error: null } || input.Capture.ResponseUrl != url)
        {
            await RejectAsync(input, input.Capture.Error ?? "UnprovenOfficialResponse", cancellationToken);
            throw new InvalidDataException(input.Capture.Error ?? "UnprovenOfficialResponse");
        }
        return input;
    }

    private async Task RejectAsync(DocumentArchiveInput input, string reason, CancellationToken cancellationToken)
    {
        await _provenance.CompleteAttemptAsync(new(input.AttemptId, input.Capture.Id, DateTimeOffset.UtcNow, "failed", reason), cancellationToken);
        await _journal.CompleteItemAsync(input.ItemId, "quarantined", reason, cancellationToken);
    }
}
