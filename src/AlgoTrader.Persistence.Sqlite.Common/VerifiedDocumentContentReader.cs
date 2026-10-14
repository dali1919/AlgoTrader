using System.Text;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class VerifiedDocumentContentReader(string connectionString, ContentStorageOptions? options = null) : IDocumentContentReader
{
    private readonly ContentStorageOptions _options = options ?? new();

    public async Task<DocumentContentDescriptor> GetDescriptorAsync(string versionId, CancellationToken cancellationToken)
    {
        _options.Validate();
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        return (await ResolveAsync(db, null, versionId, cancellationToken)).Descriptor;
    }

    public async Task<Stream> OpenFullTextUtf8Async(string versionId, CancellationToken cancellationToken)
    {
        _options.Validate();
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        var content = await ResolveAsync(db, null, versionId, cancellationToken);
        if (content.Descriptor.StorageMode == "external")
        {
            var payloadId = content.Descriptor.PayloadId ?? throw new InvalidDataException("Full text payload reference is absent.");
            if (payloadId != content.Descriptor.ContentHash)
            {
                throw new InvalidDataException("Extraction hash and full-text payload identity differ.");
            }
            return await DocumentPayloadStore.OpenTextAsync(db, null, payloadId, _options, cancellationToken);
        }
        var text = content.Text ?? throw new InvalidDataException("Inline text is absent.");
        if (ContentFingerprint.ComputeSha256Hex(text) != content.Descriptor.ContentHash)
        {
            throw new InvalidDataException("Inline full text checksum mismatch.");
        }
        return new MemoryStream(Encoding.UTF8.GetBytes(text), false);
    }

    public async Task<string> ReadTextAsync(string versionId, CancellationToken cancellationToken, long? maximumBytes = null)
    {
        var maximum = Math.Min(maximumBytes ?? _options.MaximumMaterializedBytes, _options.MaximumMaterializedBytes);
        if (maximum < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        }
        var descriptor = await GetDescriptorAsync(versionId, cancellationToken);
        if (descriptor.DecodedByteCount > maximum)
        {
            throw new ContentReadLimitExceededException("Full text exceeds the materialized response limit; use the streaming endpoint.");
        }
        await using var stream = await OpenFullTextUtf8Async(versionId, cancellationToken);
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false);
        string text;
        try
        {
            text = await reader.ReadToEndAsync(cancellationToken);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("Full text is not valid UTF-8.", exception);
        }
        if (Encoding.UTF8.GetByteCount(text) > maximum || ContentFingerprint.ComputeSha256Hex(text) != descriptor.ContentHash)
        {
            throw new InvalidDataException("Full text identity or length changed during resolution.");
        }
        return text;
    }

    internal static async Task<(DocumentContentDescriptor Descriptor, string? Text)> ResolveAsync(SqliteConnection db,
        SqliteTransaction? transaction, string versionId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", versionId);
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='document_snapshots'";
        if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 0)
        {
            command.CommandText = "SELECT text,content_hash FROM document_snapshots WHERE id=$id";
            await using var snapshot = await command.ExecuteReaderAsync(cancellationToken);
            if (await snapshot.ReadAsync(cancellationToken))
            {
                return Inline(versionId, snapshot.GetString(0), snapshot.GetString(1));
            }
        }
        command.CommandText = """
            SELECT v.text,v.content_hash,v.text_storage_mode,v.text_payload_id,p.decoded_byte_count
            FROM document_extraction_versions v LEFT JOIN document_content_payloads p ON p.id=v.text_payload_id
            WHERE v.document_id || ':extraction:' || v.id=$id
            OR v.id=(SELECT version_id FROM document_current_extraction_refs WHERE document_id=$id)
            """;
        await using (var extraction = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await extraction.ReadAsync(cancellationToken))
            {
                if (extraction.GetString(2) == "inline")
                {
                    return Inline(versionId, extraction.GetString(0), extraction.GetString(1));
                }
                if (extraction.IsDBNull(3) || extraction.IsDBNull(4))
                {
                    throw new InvalidDataException("Full text payload reference is absent.");
                }
                return (new(versionId, extraction.GetString(1), "external", extraction.GetString(3), extraction.GetInt64(4)), null);
            }
        }
        command.CommandText = "SELECT text,content_hash FROM historical_document_versions WHERE document_id || ':version:' || id=$id";
        await using (var legacy = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await legacy.ReadAsync(cancellationToken))
            {
                return Inline(versionId, legacy.GetString(0), legacy.GetString(1));
            }
        }
        command.CommandText = "SELECT text,content_hash FROM historical_documents WHERE id=$id";
        await using (var projection = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await projection.ReadAsync(cancellationToken))
            {
                var text = projection.GetString(0);
                var hash = projection.GetString(1);
                return Inline(versionId, text, hash.Length == 0 ? ContentFingerprint.ComputeSha256Hex(text) : hash);
            }
        }
        throw new KeyNotFoundException("Document version was not found.");
    }

    private static (DocumentContentDescriptor Descriptor, string? Text) Inline(string id, string text, string hash) =>
        (new(id, hash.ToUpperInvariant(), "inline", null, Encoding.UTF8.GetByteCount(text)), text);
}
