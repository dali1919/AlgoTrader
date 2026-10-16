using System.Text.Json;
using AlgoTrader.DocumentProcessing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public static class LegacyMarketHistoryTransfer
{
    public static async Task CopyAsync(string legacyConnection, string riskConnection, CancellationToken cancellationToken)
    {
        var source = SpecialistDatabaseOptions.CanonicalPath(new SqliteConnectionStringBuilder(legacyConnection).DataSource);
        var target = SpecialistDatabaseOptions.CanonicalPath(new SqliteConnectionStringBuilder(riskConnection).DataSource);
        if (source == target || !File.Exists(source))
        {
            return;
        }
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(riskConnection) { ForeignKeys = true, Pooling = false }.ToString());
        await db.OpenAsync(cancellationToken);
        db.CreateFunction("market_fingerprint", (string json) => MarketRevisionJournal.Fingerprint(
            JsonSerializer.Deserialize<MarketBarInput>(json) ?? throw new InvalidDataException("Legacy market payload is absent.")));
        db.CreateFunction("catalog_fingerprint", (string json) => ContentFingerprint.ComputeSha256Hex(json));
        await using var attach = db.CreateCommand();
        attach.CommandText = "ATTACH DATABASE $source AS legacy";
        // Microsoft.Data.Sqlite treats ATTACH filenames as paths on this runtime.
        // All transfer writes explicitly target main; legacy is only queried.
        attach.Parameters.AddWithValue("$source", source);
        await attach.ExecuteNonQueryAsync(cancellationToken);
        await using var transaction = db.BeginTransaction();
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM legacy.sqlite_master WHERE type='table'";
        var tables = new HashSet<string>(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                tables.Add(reader.GetString(0));
            }
        }
        if (tables.Contains("market_bar_revisions"))
        {
            command.CommandText = "SELECT COUNT(*) FROM legacy.market_bar_revisions WHERE market_fingerprint(payload_json) != data_hash";
            if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 0)
            {
                throw new InvalidDataException("Legacy market checksum differs from its retained payload.");
            }
            command.CommandText = """
                SELECT COUNT(*) FROM legacy.market_bar_revisions l JOIN main.market_bar_revisions r ON r.id=l.id
                WHERE r.payload_json != l.payload_json OR r.data_hash != l.data_hash OR r.captured_ticks != l.captured_ticks
                    OR r.symbol != l.symbol OR r.bar_ticks != l.bar_ticks OR r.provider != l.provider
                    OR r.instrument_id IS NOT l.instrument_id OR r.catalog_version_id IS NOT l.catalog_version_id
                    OR r.bar_size != l.bar_size OR r.adjustment != l.adjustment
                """;
            if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 0)
            {
                throw new InvalidDataException("Legacy and Risk market versions conflict under the same identity.");
            }
            if (tables.Contains("instrument_catalog_versions"))
            {
                command.CommandText = """
                    SELECT COUNT(*) FROM legacy.instrument_catalog_versions l
                    LEFT JOIN main.instrument_catalog_versions r ON r.id=l.id
                    WHERE catalog_fingerprint(l.payload_json) != l.content_hash
                        OR (r.id IS NOT NULL AND (r.payload_json != l.payload_json OR r.content_hash != l.content_hash))
                    """;
                if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 0)
                {
                    throw new InvalidDataException("Legacy catalog identity or checksum conflicts with Risk.");
                }
                command.CommandText = """
                    CREATE TEMP TABLE market_catalog_transfer AS SELECT l.id FROM legacy.instrument_catalog_versions l
                    WHERE NOT EXISTS(SELECT 1 FROM main.instrument_catalog_versions r WHERE r.id=l.id);
                    INSERT INTO main.instrument_catalog_versions SELECT l.* FROM legacy.instrument_catalog_versions l
                    WHERE l.id IN (SELECT id FROM market_catalog_transfer);
                    """;
                await command.ExecuteNonQueryAsync(cancellationToken);
                foreach (var table in new[] { "catalog_instruments", "catalog_research_assets", "catalog_provider_mappings", "catalog_research_bindings", "catalog_universe_memberships" })
                {
                    if (tables.Contains(table))
                    {
                        command.CommandText = $"INSERT INTO main.{table} SELECT l.* FROM legacy.{table} l WHERE l.catalog_version_id IN (SELECT id FROM market_catalog_transfer)";
                        await command.ExecuteNonQueryAsync(cancellationToken);
                    }
                }
            }
            command.CommandText = """
                INSERT INTO main.market_bar_revisions(id,symbol,bar_ticks,provider,instrument_id,catalog_version_id,
                    bar_size,adjustment,data_hash,payload_json,captured_ticks)
                SELECT l.id,l.symbol,l.bar_ticks,l.provider,l.instrument_id,l.catalog_version_id,
                    l.bar_size,l.adjustment,l.data_hash,l.payload_json,l.captured_ticks
                FROM legacy.market_bar_revisions l WHERE NOT EXISTS(SELECT 1 FROM main.market_bar_revisions r WHERE r.id=l.id)
                ORDER BY l.sequence
                """;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        if (tables.Contains("MarketBars"))
        {
            command.CommandText = "PRAGMA legacy.table_info('MarketBars')";
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    columns.Add(reader.GetString(1));
                }
            }
            if (columns.Contains("AdjustedClose") != columns.Contains("AdjustedCloseBasis"))
            {
                throw new InvalidDataException("Legacy adjusted-price schema is incomplete.");
            }
            // Only these two fixed SQL fragments can be selected; legacy files are not altered.
            var adjusted = columns.Contains("AdjustedClose") ? "l.AdjustedClose,l.AdjustedCloseBasis" : "NULL,NULL";
            command.CommandText = $"""
                INSERT INTO main.MarketBars(Symbol,TimestampUtc,Open,High,Low,Close,Volume,Provider,AdjustedClose,AdjustedCloseBasis)
                SELECT l.Symbol,l.TimestampUtc,l.Open,l.High,l.Low,l.Close,l.Volume,l.Provider,{adjusted} FROM legacy.MarketBars l
                WHERE NOT EXISTS(SELECT 1 FROM main.MarketBars r WHERE r.Symbol=l.Symbol AND r.TimestampUtc=l.TimestampUtc)
                """;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        command.CommandText = "PRAGMA main.foreign_key_check";
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidDataException("Risk market transfer has unresolved foreign keys.");
            }
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
