using AlgoTrader.Persistence;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public static class LegacySpecialistMigration
{
    public static async Task MigrateAsync(string legacyConnection, SpecialistDatabaseOptions options, CancellationToken cancellationToken)
    {
        options.Validate();
        var legacyPath = SpecialistDatabaseOptions.CanonicalPath(new SqliteConnectionStringBuilder(legacyConnection).DataSource);
        if (!File.Exists(legacyPath))
        {
            return;
        }
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            var destination = SpecialistDatabaseOptions.CanonicalPath(options.Paths[domain]);
            if (destination == legacyPath)
            {
                throw new ArgumentException("Specialist paths must differ from the legacy database.");
            }
            if (File.Exists(destination))
            {
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var staging = destination + ".migration-" + Guid.NewGuid().ToString("N");
            try
            {
                await using (var source = new SqliteConnection(new SqliteConnectionStringBuilder(legacyConnection) { Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
                await using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = staging, Pooling = false }.ToString()))
                {
                    await source.OpenAsync(cancellationToken);
                    await target.OpenAsync(cancellationToken);
                    source.BackupDatabase(target);
                    await PruneAsync(target, domain, cancellationToken);
                    await using var check = target.CreateCommand();
                    check.CommandText = "PRAGMA integrity_check";
                    if (await check.ExecuteScalarAsync(cancellationToken) as string != "ok")
                    {
                        throw new InvalidDataException("Specialist migration failed its integrity check.");
                    }
                    check.CommandText = "PRAGMA foreign_key_check";
                    await using var reader = await check.ExecuteReaderAsync(cancellationToken);
                    if (await reader.ReadAsync(cancellationToken))
                    {
                        throw new InvalidDataException("Specialist migration has unresolved foreign keys.");
                    }
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(staging, destination, false);
            }
            finally
            {
                if (File.Exists(staging))
                {
                    File.Delete(staging);
                }
            }
        }
    }

    private static bool Keep(string table, PersistenceDomain domain)
    {
        if (table is "data_model_migrations" or "analysis_workflows" or "agent_runs" or "agent_results" or "agent_result_dependencies" or "agent_input_manifests")
        {
            return true;
        }
        var documents = table.StartsWith("document_", StringComparison.Ordinal) || table.StartsWith("historical_document", StringComparison.Ordinal)
            || table.StartsWith("legacy_document_", StringComparison.Ordinal) || table.StartsWith("commoncrawl_", StringComparison.Ordinal);
        return domain switch
        {
            PersistenceDomain.Macro => documents || table.StartsWith("macro_", StringComparison.Ordinal) || table == "external_macro_observations",
            PersistenceDomain.Equity => documents || table.StartsWith("equity_", StringComparison.Ordinal),
            PersistenceDomain.News => documents || table.StartsWith("news_", StringComparison.Ordinal) || table == "external_news_candidates",
            PersistenceDomain.Risk => table.StartsWith("risk_", StringComparison.Ordinal) || table.StartsWith("market_", StringComparison.Ordinal)
                || table.StartsWith("instrument_", StringComparison.Ordinal) || table.StartsWith("catalog_", StringComparison.Ordinal) || table.StartsWith("trading_calendar", StringComparison.Ordinal)
                || table is "MarketBars" or "Instruments",
            _ => false
        };
    }

    private static string ScopeSql(PersistenceDomain domain)
    {
        const string inputs = "COALESCE(json_array_length(request_json,'$.Inputs'),0)>0";
        const string family = "COALESCE(json_extract(value,'$.Family'),'')";
        return domain switch
        {
            PersistenceDomain.Macro => inputs + " AND NOT EXISTS(SELECT 1 FROM json_each(request_json,'$.Inputs') WHERE " + family + "!='macro')",
            PersistenceDomain.Risk => inputs + " AND NOT EXISTS(SELECT 1 FROM json_each(request_json,'$.Inputs') WHERE " + family + "!='market')",
            PersistenceDomain.Equity => "EXISTS(SELECT 1 FROM json_each(request_json,'$.Inputs') WHERE " + family + "='filing')"
                + " AND NOT EXISTS(SELECT 1 FROM json_each(request_json,'$.Inputs') WHERE " + family + " NOT IN ('filing','document'))",
            PersistenceDomain.News => inputs + " AND NOT EXISTS(SELECT 1 FROM json_each(request_json,'$.Inputs') WHERE " + family + " NOT IN ('news-event','document'))",
            _ => throw new ArgumentOutOfRangeException(nameof(domain))
        };
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static async Task PruneAsync(SqliteConnection db, PersistenceDomain domain, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys=OFF";
        await command.ExecuteNonQueryAsync(cancellationToken);
        var tables = new List<string>();
        var triggers = new List<(string Name, string Sql)>();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'";
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                tables.Add(reader.GetString(0));
            }
        }
        command.CommandText = "SELECT name,sql FROM sqlite_master WHERE type='trigger' AND tbl_name IN ('analysis_workflows','agent_input_manifests','agent_results','agent_runs','agent_result_dependencies')";
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                triggers.Add((reader.GetString(0), reader.GetString(1)));
            }
        }
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        command.Transaction = transaction;
        foreach (var table in tables.Where(table => !Keep(table, domain)))
        {
            command.CommandText = "DROP TABLE " + Quote(table);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        foreach (var trigger in triggers)
        {
            command.CommandText = "DROP TRIGGER " + Quote(trigger.Name);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        if (tables.Contains("agent_results") && tables.Contains("agent_runs"))
        {
            command.Parameters.AddWithValue("$domain", domain.ToString());
            if (tables.Contains("agent_result_dependencies"))
            {
                command.CommandText = "DELETE FROM agent_result_dependencies WHERE result_id IN (SELECT id FROM agent_runs WHERE agent!=$domain)";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            command.CommandText = "DELETE FROM agent_results WHERE id IN (SELECT id FROM agent_runs WHERE agent!=$domain); DELETE FROM agent_runs WHERE agent!=$domain";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        if (tables.Contains("analysis_workflows"))
        {
            var scope = ScopeSql(domain);
            var owned = tables.Contains("agent_runs") ? "id IN (SELECT workflow_id FROM agent_runs)" : "0";
            if (domain == PersistenceDomain.Risk && tables.Contains("risk_feature_versions"))
            {
                owned += " OR id IN (SELECT snapshot_id FROM risk_feature_versions)";
            }
            if (tables.Contains("agent_input_manifests"))
            {
                command.CommandText = $"DELETE FROM agent_input_manifests WHERE id IN (SELECT id FROM analysis_workflows WHERE NOT ({scope}) AND NOT ({owned}))";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            var frozen = tables.Contains("agent_input_manifests") ? "id IN (SELECT id FROM agent_input_manifests)" : "0";
            command.CommandText = $"DELETE FROM analysis_workflows WHERE NOT ({scope}) AND NOT ({owned}) AND NOT ({frozen})";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        foreach (var trigger in triggers)
        {
            command.CommandText = trigger.Sql;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        if (tables.Contains("data_model_migrations"))
        {
            command.CommandText = "DELETE FROM data_model_migrations WHERE component NOT IN ('analysis-contracts','agent-input-manifests',$source,$feature,$market,$adjusted,$catalog,$calendar,$documents,$content,$completeness,$ingestion)";
            command.Parameters.AddWithValue("$source", domain switch
            {
                PersistenceDomain.Macro => "macro-sources",
                PersistenceDomain.Equity => "equity-sources",
                PersistenceDomain.News => "news-sources",
                _ => ""
            });
            command.Parameters.AddWithValue("$feature", domain switch
            {
                PersistenceDomain.News => "news-agent",
                PersistenceDomain.Risk => "risk-agent",
                _ => ""
            });
            command.Parameters.AddWithValue("$market", domain == PersistenceDomain.Risk ? "market-revisions" : "");
            command.Parameters.AddWithValue("$adjusted", domain == PersistenceDomain.Risk ? "market-adjusted-close" : "");
            command.Parameters.AddWithValue("$catalog", domain == PersistenceDomain.Risk ? "instrument-catalog" : "");
            command.Parameters.AddWithValue("$calendar", domain == PersistenceDomain.Risk ? "trading-calendar" : "");
            command.Parameters.AddWithValue("$documents", domain == PersistenceDomain.Risk ? "" : "document-provenance");
            command.Parameters.AddWithValue("$content", domain == PersistenceDomain.Risk ? "" : "document-content");
            command.Parameters.AddWithValue("$completeness", domain == PersistenceDomain.Risk ? "" : "document-completeness");
            command.Parameters.AddWithValue("$ingestion", domain == PersistenceDomain.Risk ? "" : "document-ingestion");
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
