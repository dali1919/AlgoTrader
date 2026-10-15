using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlgoTrader.Domain;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteCorporateReportStore(string connectionString, TimeProvider? clock = null) : AlgoTrader.Persistence.Equity.ICorporateReportStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        SqliteDataModelMigration.ApplyAsync(connectionString, "equity-sources", 1, CorporateSourceSql.Schema, cancellationToken);

    public async Task<CorporateReportSource> GetFilingAsync(string versionId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT payload_json,content_hash FROM equity_filing_versions WHERE id=$id";
        command.Parameters.AddWithValue("$id", versionId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new KeyNotFoundException("Exact corporate source version is absent.");
        }
        var source = Decode(reader.GetString(0), reader.GetString(1));
        if (source.Id != versionId)
        {
            throw new InvalidDataException("Corporate payload identity differs from its exact version.");
        }
        return source;
    }

    public async Task SaveAsync(CorporateReportSource source, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(source.Id) || !Regex.IsMatch(source.IssuerId, "^sec:[0-9]{10}$")
            || source.Status is not ("complete" or "partial") || source.Facts is null || source.SubmissionsCaptureId is null
            || source.Facts.Length > 100000 || source.Facts.Any(fact => fact.Accession != source.Accession))
        {
            throw new ArgumentException("Invalid official corporate source.");
        }
        var canonical = source with
        {
            PublishedAtUtc = source.PublishedAtUtc.ToUniversalTime(),
            Facts = source.Facts.OrderBy(fact => fact.EvidencePath, StringComparer.Ordinal).ToArray()
        };
        var requestHash = ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(canonical with
        {
            RecordedAtUtc = DateTimeOffset.UnixEpoch,
            FactsCaptureId = "",
            SubmissionsCaptureId = ""
        }));
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true }.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", canonical.Id);
        command.CommandText = "SELECT request_hash,payload_json,content_hash FROM equity_filing_versions WHERE id=$id";
        await using (var previous = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await previous.ReadAsync(cancellationToken))
            {
                Decode(previous.GetString(1), previous.GetString(2));
                if (previous.GetString(0) != requestHash)
                {
                    throw new InvalidOperationException("Official filing versions are immutable.");
                }
                await transaction.CommitAsync(cancellationToken);
                return;
            }
        }
        var provenance = new SqliteDocumentProvenanceStore(connectionString);
        var factsCapture = await provenance.GetCaptureAsync(canonical.FactsCaptureId, cancellationToken);
        var submissionsCapture = await provenance.GetCaptureAsync(canonical.SubmissionsCaptureId!, cancellationToken);
        if (factsCapture is not { RawComplete: true, RawBytes: not null, Error: null }
            || submissionsCapture is not { RawComplete: true, RawBytes: not null, Error: null }
            || factsCapture.SourceUrl != "https://data.sec.gov/api/xbrl/companyfacts/CIK" + canonical.IssuerId[4..] + ".json"
            || submissionsCapture.SourceUrl != "https://data.sec.gov/submissions/CIK" + canonical.IssuerId[4..] + ".json")
        {
            throw new ArgumentException("Corporate facts/publication require retained official SEC captures.");
        }
        var expectedFacts = SecCompanyFactsParser.Parse(Encoding.UTF8.GetString(factsCapture.RawBytes), canonical.IssuerId[4..], canonical.Accession);
        var descriptor = SecSubmissionsParser.Parse(Encoding.UTF8.GetString(submissionsCapture.RawBytes), canonical.IssuerId[4..], 25)
            .SingleOrDefault(report => report.Accession == canonical.Accession);
        if (descriptor is null || descriptor.Form != canonical.Form || descriptor.PublishedAtUtc != canonical.PublishedAtUtc
            || JsonSerializer.Serialize(expectedFacts) != JsonSerializer.Serialize(canonical.Facts)
            || canonical.Status == "complete" && expectedFacts.Length == 0)
        {
            throw new ArgumentException("Corporate fields differ from the retained official publication/facts.");
        }
        command.CommandText = "SELECT id,source_url,extraction_status FROM document_extraction_versions WHERE document_id || ':extraction:' || id=$text";
        command.Parameters.AddWithValue("$text", canonical.TextVersionId);
        long versionId;
        await using (var text = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await text.ReadAsync(cancellationToken) || text.GetString(1) != descriptor.PrimaryUrl
                || canonical.Status == "complete" && text.GetString(2) != "complete")
            {
                throw new ArgumentException("Corporate source does not reference its official complete document version.");
            }
            versionId = text.GetInt64(0);
        }
        await using (var text = await new VerifiedDocumentContentReader(connectionString).OpenFullTextUtf8Async(canonical.TextVersionId, cancellationToken))
        {
            await text.CopyToAsync(Stream.Null, cancellationToken);
        }
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        if (factsCapture.CapturedAt > now || submissionsCapture.CapturedAt > now)
        {
            throw new ArgumentException("Corporate source capture has not yet been observed.");
        }
        canonical = canonical with
        {
            RecordedAtUtc = now
        };
        var json = JsonSerializer.Serialize(canonical);
        command.CommandText = "INSERT INTO equity_filing_versions VALUES($id,$issuer,$accession,$published,$recorded,$version,$facts,$submissions,$request,$json,$hash)";
        command.Parameters.AddWithValue("$issuer", canonical.IssuerId);
        command.Parameters.AddWithValue("$accession", canonical.Accession);
        command.Parameters.AddWithValue("$published", canonical.PublishedAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$recorded", canonical.RecordedAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$version", versionId);
        command.Parameters.AddWithValue("$facts", canonical.FactsCaptureId);
        command.Parameters.AddWithValue("$submissions", canonical.SubmissionsCaptureId);
        command.Parameters.AddWithValue("$request", requestHash);
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(json));
        await command.ExecuteNonQueryAsync(cancellationToken);
        foreach (var fact in canonical.Facts)
        {
            command.Parameters.Clear();
            command.CommandText = "INSERT INTO equity_fact_values VALUES($id,$path,$taxonomy,$concept,$unit,$value,$start,$end,$filed)";
            command.Parameters.AddWithValue("$id", canonical.Id);
            command.Parameters.AddWithValue("$path", fact.EvidencePath);
            command.Parameters.AddWithValue("$taxonomy", fact.Taxonomy);
            command.Parameters.AddWithValue("$concept", fact.Name);
            command.Parameters.AddWithValue("$unit", fact.Unit);
            command.Parameters.AddWithValue("$value", (object?)fact.Value?.ToString(CultureInfo.InvariantCulture) ?? DBNull.Value);
            command.Parameters.AddWithValue("$start", (object?)fact.StartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? DBNull.Value);
            command.Parameters.AddWithValue("$end", fact.EndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$filed", fact.FiledDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<CorporateReportSource[]> ReadReportsAsync(string issuerId, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken)
    {
        if (!Regex.IsMatch(issuerId, "^sec:[0-9]{10}$") || temporalMode is not ("StrictObservedAsOf" or "HistoricalReconstruction"))
        {
            throw new ArgumentException("Invalid corporate source scope or temporal policy.");
        }
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT payload_json,content_hash FROM equity_filing_versions WHERE issuer_id=$issuer AND published_ticks<=$asof AND ($strict=0 OR recorded_ticks<=$asof) ORDER BY published_ticks DESC,id LIMIT 1001";
        command.Parameters.AddWithValue("$issuer", issuerId);
        command.Parameters.AddWithValue("$asof", asOfUtc.UtcTicks);
        command.Parameters.AddWithValue("$strict", temporalMode == "StrictObservedAsOf" ? 1 : 0);
        var reports = new List<CorporateReportSource>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            reports.Add(Decode(reader.GetString(0), reader.GetString(1)));
        }
        if (reports.Count > 1000)
        {
            throw new ContentReadLimitExceededException("Corporate source window exceeds the bounded report profile.");
        }
        return reports.ToArray();
    }

    private static CorporateReportSource Decode(string json, string hash)
    {
        if (ContentFingerprint.ComputeSha256Hex(json) != hash)
        {
            throw new InvalidDataException("Official corporate source checksum mismatch.");
        }
        return JsonSerializer.Deserialize<CorporateReportSource>(json) ?? throw new InvalidDataException("Corporate source is absent.");
    }
}
