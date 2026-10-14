using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

internal static class DocumentPayloadStore
{
    internal static async Task<string> WriteTextAsync(SqliteConnection db, SqliteTransaction transaction, string text,
        ContentStorageOptions options, CancellationToken cancellationToken)
    {
        options.Validate();
        var utf8 = new UTF8Encoding(false, true);
        var size = utf8.GetByteCount(text);
        if (size > options.MaximumDecodedBytes)
        {
            throw new ContentReadLimitExceededException("Full text exceeds the configured decoded storage limit.");
        }
        var decoded = utf8.GetBytes(text);
        var hash = Hash(decoded);
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, true))
        {
            await gzip.WriteAsync(decoded, cancellationToken);
        }
        var body = compressed.ToArray();
        var codec = "gzip";
        if (body.Length >= decoded.Length)
        {
            body = decoded;
            codec = "identity";
        }
        if (body.Length > options.MaximumStoredBytes)
        {
            throw new ContentReadLimitExceededException("Full text exceeds the configured stored payload limit.");
        }
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO document_content_payloads VALUES($id,$codec,$body,$size,$decoded,$stored_hash) ON CONFLICT(id) DO NOTHING";
        command.Parameters.AddWithValue("$id", hash);
        command.Parameters.AddWithValue("$codec", codec);
        command.Parameters.AddWithValue("$body", body);
        command.Parameters.AddWithValue("$size", body.Length);
        command.Parameters.AddWithValue("$decoded", decoded.Length);
        command.Parameters.AddWithValue("$stored_hash", Hash(body));
        await command.ExecuteNonQueryAsync(cancellationToken);
        // Existing representations may use another codec. Validate their decoded identity before reuse.
        await using var verified = await OpenTextAsync(db, transaction, hash, options, cancellationToken);
        await verified.CopyToAsync(Stream.Null, cancellationToken);
        return hash;
    }

    internal static async Task<Stream> OpenTextAsync(SqliteConnection db, SqliteTransaction? transaction, string id,
        ContentStorageOptions options, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT codec,body,stored_byte_count,decoded_byte_count,stored_hash FROM document_content_payloads WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidDataException("The full text payload is missing.");
        }
        var stored = reader.GetInt64(2);
        var expected = reader.GetInt64(3);
        if (stored > options.MaximumStoredBytes || expected > options.MaximumDecodedBytes)
        {
            throw new ContentReadLimitExceededException("Full text payload exceeds configured read limits.");
        }
        var bytes = (byte[])reader.GetValue(1);
        if (bytes.LongLength != stored || Hash(bytes) != reader.GetString(4))
        {
            throw new InvalidDataException("Stored full text checksum or length mismatch.");
        }
        var codec = reader.GetString(0);
        if (codec is not ("identity" or "gzip"))
        {
            throw new InvalidDataException("Unsupported full text codec.");
        }
        using var input = new MemoryStream(bytes, false);
        using Stream decoded = codec == "gzip" ? new GZipStream(input, CompressionMode.Decompress) : input;
        var path = Path.Combine(Path.GetTempPath(), "algotrader-content-" + Guid.NewGuid().ToString("N"));
        var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 32768,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[32768];
            long total = 0;
            int count;
            while ((count = await decoded.ReadAsync(buffer, cancellationToken)) != 0)
            {
                total += count;
                if (total > expected || total > options.MaximumDecodedBytes)
                {
                    throw new InvalidDataException("Decoded full text exceeds its declared length.");
                }
                hash.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
            }
            if (total != expected || Convert.ToHexString(hash.GetHashAndReset()) != id)
            {
                throw new InvalidDataException("Decoded full text checksum or length mismatch.");
            }
            output.Position = 0;
            return output;
        }
        catch
        {
            await output.DisposeAsync();
            throw;
        }
    }

    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
