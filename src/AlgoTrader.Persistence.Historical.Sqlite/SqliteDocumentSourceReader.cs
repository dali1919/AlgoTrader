using System.Globalization;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteDocumentSourceReader(string connectionString) : IDocumentSourceReader
{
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

}
