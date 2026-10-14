using System.Globalization;
using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteNativeSourceVersionReader(string connectionString) : INativeSourceVersionReader
{
    public async Task<NativeMacroVintage> GetMacroAsync(string versionId, CancellationToken cancellationToken)
    {
        var row = await ReadPayloadAsync("SELECT payload_json,content_hash FROM macro_source_versions WHERE id=$id", versionId, cancellationToken);
        var source = SqliteMacroSourceStore.Decode(row.Json, row.Hash);
        if (source.VersionId != versionId)
        {
            throw new InvalidDataException("Macro payload identity differs from its exact version.");
        }
        return source;
    }

    public async Task<CorporateReportSource> GetFilingAsync(string versionId, CancellationToken cancellationToken)
    {
        var row = await ReadPayloadAsync("SELECT payload_json,content_hash FROM equity_filing_versions WHERE id=$id", versionId, cancellationToken);
        var source = JsonSerializer.Deserialize<CorporateReportSource>(row.Json) ?? throw new InvalidDataException("Corporate source payload is absent.");
        if (source.Id != versionId)
        {
            throw new InvalidDataException("Corporate payload identity differs from its exact version.");
        }
        return source;
    }

    public async Task<NativeNewsEvent> GetNewsEventAsync(string versionId, CancellationToken cancellationToken)
    {
        var row = await ReadPayloadAsync("SELECT payload_json,content_hash FROM news_event_versions WHERE id=$id", versionId, cancellationToken);
        var source = JsonSerializer.Deserialize<NativeNewsEvent>(row.Json) ?? throw new InvalidDataException("News source payload is absent.");
        if (source.VersionId != versionId || ContentFingerprint.ComputeSha256Hex(source.RawLine) != versionId)
        {
            throw new InvalidDataException("News payload identity differs from its exact version.");
        }
        return source;
    }

    public async Task<NativeMarketObservation> GetMarketAsync(string versionId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT payload_json,data_hash,captured_ticks FROM market_bar_revisions WHERE id=$id";
        command.Parameters.AddWithValue("$id", versionId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new KeyNotFoundException("Exact market source version is absent.");
        }
        return SqliteMarketObservationReader.Decode(versionId, reader.GetString(0), reader.GetString(1), reader.GetInt64(2));
    }

    public async Task<AnalysisDocumentSource> GetDocumentAsync(string versionId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT source_url,content_hash,first_available_at FROM document_extraction_versions WHERE document_id || ':extraction:' || id=$id";
        command.Parameters.AddWithValue("$id", versionId);
        string url;
        string hash;
        DateTimeOffset available;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new KeyNotFoundException("Exact document source version is absent.");
            }
            url = reader.GetString(0);
            hash = reader.GetString(1);
            available = DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture);
        }
        var text = await new VerifiedDocumentContentReader(connectionString).ReadTextAsync(versionId, cancellationToken);
        if (ContentFingerprint.ComputeSha256Hex(text) != hash)
        {
            throw new InvalidDataException("Exact document source checksum mismatch.");
        }
        return new(versionId, url, hash, available, text);
    }

    private async Task<(string Json, string Hash)> ReadPayloadAsync(string query, string versionId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        // Query text is supplied only by the fixed source-family methods above; source IDs are always parameters.
        command.CommandText = query;
        command.Parameters.AddWithValue("$id", versionId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new KeyNotFoundException("Exact native source version is absent.");
        }
        var json = reader.GetString(0);
        var hash = reader.GetString(1);
        if (ContentFingerprint.ComputeSha256Hex(json) != hash)
        {
            throw new InvalidDataException("Exact native source checksum mismatch.");
        }
        return (json, hash);
    }
}
