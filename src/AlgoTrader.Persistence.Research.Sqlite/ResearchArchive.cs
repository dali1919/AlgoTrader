using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class ResearchArchive(string connection, AlgoTrader.Domain.ContentStorageOptions? contentOptions = null) : IResearchArchive
{
    private const string EligiblePredicate = """
        utc_ticks(published_at)<=utc_ticks(available_at)
        AND (LENGTH(TRIM(text))>0 OR EXISTS(SELECT 1 FROM document_extraction_versions x
            WHERE x.document_id || ':extraction:' || x.id=docs.id AND x.text_storage_mode='external'))
        AND kind!='gdelt-metadata' AND source_url LIKE 'https://%'
        """;

    public Task InitializeAsync(CancellationToken cancellationToken) =>
        SqliteDocumentCollectionSchema.InitializeAsync(connection, cancellationToken);

    public async Task SaveAnalyzedAsync(string id, AlgoTrader.Domain.SourceDocument document, EvidenceClaim[] claims, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM document_snapshots WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        if (Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken)) > 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        await SaveAsync(new(id, document.Url, document.Text, new Uri(document.Url).Host, document.FirstSeenAt, now, now, "live-collection", Claims: claims), cancellationToken);
    }

    public async Task SaveAsync(DocumentSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (snapshot.CollectedAt < snapshot.FirstAvailableAt || snapshot.FirstAvailableAt < snapshot.PublishedAt || snapshot.CollectedAt > DateTimeOffset.UtcNow.AddMinutes(1) || snapshot.AvailabilityBasis is not ("live-collection" or "archive-capture" or "provider-timestamp") || snapshot.Kind is not ("article" or "news-title" or "gdelt-metadata") || (snapshot.AvailabilityBasis == "live-collection" && snapshot.FirstAvailableAt != snapshot.CollectedAt))
        {
            throw new ArgumentException("Invalid snapshot provenance");
        }

        ResearchSignalExtractor.Validate([new(snapshot.Id, snapshot.SourceUrl, snapshot.PublishedAt, snapshot.FirstAvailableAt, snapshot.Text, snapshot.Publisher, false, snapshot.RelatedSymbols, snapshot.Kind, snapshot.Claims)]);
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO document_snapshots VALUES($id,$url,$text,$publisher,$published,$available,$collected,$basis,$hash,$symbols,$claims,$kind)
            ON CONFLICT(id) DO NOTHING;
            """;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(snapshot.Text)));
        foreach (var (key, value) in new (string, object)[]
        {
            ("$id", snapshot.Id),
            ("$url", snapshot.SourceUrl),
            ("$text", snapshot.Text),
            ("$publisher", snapshot.Publisher),
            ("$published", snapshot.PublishedAt.ToUniversalTime().ToString("O")),
            ("$available", snapshot.FirstAvailableAt.ToUniversalTime().ToString("O")),
            ("$collected", snapshot.CollectedAt.ToUniversalTime().ToString("O")),
            ("$basis", snapshot.AvailabilityBasis),
            ("$hash", hash),
            ("$symbols", JsonSerializer.Serialize(snapshot.RelatedSymbols ?? [])),
            ("$claims", JsonSerializer.Serialize(snapshot.Claims ?? [])),
            ("$kind", snapshot.Kind)
        }

        )
        {
            cmd.Parameters.AddWithValue(key, value);
        }

        var inserted = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (inserted == 0)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "SELECT content_hash || '|' || available_at || '|' || claims_json || '|' || symbols_json || '|' || source_url || '|' || publisher || '|' || published_at || '|' || collected_at || '|' || availability_basis || '|' || kind FROM document_snapshots WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", snapshot.Id);
            var expected = hash + "|" + snapshot.FirstAvailableAt.ToUniversalTime().ToString("O") + "|" + JsonSerializer.Serialize(snapshot.Claims ?? []) + "|" + JsonSerializer.Serialize(snapshot.RelatedSymbols ?? []) + "|" + snapshot.SourceUrl + "|" + snapshot.Publisher + "|" + snapshot.PublishedAt.ToUniversalTime().ToString("O") + "|" + snapshot.CollectedAt.ToUniversalTime().ToString("O") + "|" + snapshot.AvailabilityBasis + "|" + snapshot.Kind;
            if ((string?)await cmd.ExecuteScalarAsync(cancellationToken) != expected)
            {
                throw new InvalidOperationException("Snapshot IDs are immutable; use a new version ID");
            }
        }
    }

    public async IAsyncEnumerable<ArchiveDocumentIdentity> ReadIdentitiesAsync(DateTimeOffset from, DateTimeOffset to,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (from > to)
        {
            throw new ArgumentException("Invalid research window");
        }
        cancellationToken.ThrowIfCancellationRequested();
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        db.CreateFunction("research_sha256", (string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))), isDeterministic: true);
        db.CreateFunction("research_version_id", (string id) => long.TryParse(id.AsSpan(id.LastIndexOf(':') + 1), out var version)
            ? (long?)version : null, isDeterministic: true);
        await using var command = db.CreateCommand();
        command.CommandText = $"""
            WITH docs AS ({HistoricalDocumentResearchSql.ResearchDocumentsSql})
            SELECT id,source_url,published_at,available_at,'' AS text,publisher,kind,symbols_json,claims_json,
                COALESCE((SELECT content_hash FROM document_snapshots s WHERE s.id=docs.id),
                    (SELECT content_hash FROM document_extraction_versions x WHERE x.id=research_version_id(docs.id)
                        AND x.document_id || ':extraction:' || x.id=docs.id),
                    (SELECT content_hash FROM historical_document_versions v WHERE v.id=research_version_id(docs.id)
                        AND v.document_id || ':version:' || v.id=docs.id),
                    research_sha256(text))
            FROM docs WHERE utc_ticks(available_at) BETWEEN $from AND $to
                AND (kind='gdelt-metadata' OR ({EligiblePredicate}))
            ORDER BY id
            """;
        command.Parameters.AddWithValue("$from", from.UtcTicks);
        command.Parameters.AddWithValue("$to", to.UtcTicks);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            yield return ArchiveDocumentIdentity.Create(ReadMetadata(reader, string.Empty), reader.GetString(9));
        }
    }

    public async Task<ResearchDocument[]> ReadDocumentsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ids.Count > 100000 || ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
        {
            throw new ArgumentException("Invalid exact document identities.");
        }
        if (ids.Count == 0)
        {
            return [];
        }
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        var documents = new Dictionary<string, ResearchDocument>(StringComparer.Ordinal);
        var content = new VerifiedDocumentContentReader(connection, contentOptions);
        foreach (var batch in ids.Chunk(256))
        {
            await using var command = db.CreateCommand();
            var parameters = batch.Select((_, index) => "$id" + index).ToArray();
            command.CommandText = $"""
                WITH docs AS ({HistoricalDocumentResearchSql.ResearchDocumentsSql})
                SELECT id,source_url,published_at,available_at,'' AS text,publisher,kind,symbols_json,claims_json
                FROM docs WHERE id IN ({string.Join(',', parameters)})
                """;
            for (var index = 0; index < batch.Length; index++)
            {
                command.Parameters.AddWithValue(parameters[index], batch[index]);
            }
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var document = ReadMetadata(reader, await content.ReadTextAsync(reader.GetString(0), cancellationToken));
                documents.Add(document.Id, document);
            }
        }
        return ids.Where(documents.ContainsKey).Select(id => documents[id]).ToArray();
    }

    private static ResearchDocument ReadMetadata(SqliteDataReader reader, string text) =>
        new(reader.GetString(0), reader.GetString(1), DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture), text, reader.GetString(5), false,
            JsonSerializer.Deserialize<string[]>(reader.GetString(7)), reader.GetString(6), JsonSerializer.Deserialize<EvidenceClaim[]>(reader.GetString(8)));

    public async Task<ArchiveDataset> ReadWindowAsync(DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken)
    {
        if (from > to || limit is < 1 or > 100000)
        {
            throw new ArgumentException("Invalid research window");
        }

        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        // Rank round-robin by month, so bounded reads retain early periods instead of only latest news.
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        const string union = HistoricalDocumentResearchSql.ResearchDocumentsSql;
        cmd.CommandText = $"""
            WITH docs AS ({union}), eligible AS (
              SELECT *,substr(utc_timestamp(utc_ticks(available_at)),1,7) AS month FROM docs
              WHERE utc_ticks(available_at)>=$from AND utc_ticks(available_at)<=$to
                AND ({EligiblePredicate})), ranked AS (
              SELECT *,ROW_NUMBER() OVER(PARTITION BY month ORDER BY utc_ticks(available_at),id) AS rank FROM eligible)
            SELECT id,source_url,published_at,available_at,text,publisher,kind,symbols_json,claims_json,
              (SELECT COUNT(*) FROM eligible) FROM ranked ORDER BY rank,month,id LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$from", from.UtcDateTime.Ticks);
        cmd.Parameters.AddWithValue("$to", to.UtcDateTime.Ticks);
        cmd.Parameters.AddWithValue("$limit", limit);
        var documents = new List<ResearchDocument>();
        int available = 0;
        await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                documents.Add(new(reader.GetString(0), reader.GetString(1), DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture), DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture), await new VerifiedDocumentContentReader(connection, contentOptions).ReadTextAsync(reader.GetString(0), cancellationToken), reader.GetString(5), false, JsonSerializer.Deserialize<string[]>(reader.GetString(7)), reader.GetString(6), JsonSerializer.Deserialize<EvidenceClaim[]>(reader.GetString(8))));
                available = reader.GetInt32(9);
            }
        }

        cmd.CommandText = $"WITH docs AS ({union}) SELECT COUNT(*) FROM docs WHERE kind='gdelt-metadata' AND utc_ticks(available_at) BETWEEN $from AND $to";
        int excluded = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
        var months = documents.Select(d => d.FirstSeenAt.ToUniversalTime().ToString("yyyy-MM")).ToHashSet();
        var empty = new List<string>();
        for (var m = new DateTime(from.UtcDateTime.Year, from.UtcDateTime.Month, 1); m <= to.UtcDateTime; m = m.AddMonths(1))
        {
            if (!months.Contains(m.ToString("yyyy-MM")))
            {
                empty.Add(m.ToString("yyyy-MM"));
            }
        }

        return new(documents.OrderBy(d => d.FirstSeenAt).ThenBy(d => d.Id, StringComparer.Ordinal).ToArray(), new(available, documents.Count, empty.ToArray(), available > documents.Count, excluded));
    }
}

