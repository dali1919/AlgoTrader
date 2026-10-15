using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class SqliteDataHubStore(string macroConnection, string newsConnection) : IDataHubStore
{
    private static readonly CultureInfo _inv = CultureInfo.InvariantCulture;
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await InitializeSchemaAsync(macroConnection, true, cancellationToken);
        await InitializeSchemaAsync(newsConnection, false, cancellationToken);
    }

    private static async Task InitializeSchemaAsync(string connection, bool isMacro, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = isMacro ? """
                CREATE TABLE IF NOT EXISTS external_macro_observations(series TEXT NOT NULL,observation_date TEXT NOT NULL,
                    value REAL NOT NULL,ingested_at_utc TEXT NOT NULL,PRIMARY KEY(series,observation_date));
                CREATE TABLE IF NOT EXISTS macro_vintages(series TEXT NOT NULL,observation_date TEXT NOT NULL,value REAL NOT NULL,
                    available_at TEXT NOT NULL,source TEXT NOT NULL,PRIMARY KEY(series,observation_date,available_at));
                """ : """
                CREATE TABLE IF NOT EXISTS external_news_candidates(id TEXT PRIMARY KEY,title TEXT NOT NULL,url TEXT NOT NULL,
                    source TEXT NOT NULL,published_utc TEXT NOT NULL,first_seen_utc TEXT NOT NULL,search_query TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS idx_news_seen ON external_news_candidates(first_seen_utc);
                """;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (isMacro)
        {
            await new SqliteMacroSourceStore(connection).InitializeAsync(cancellationToken);
        }
    }

    public async Task<int> PersistMacroAsync(
        IReadOnlyList<MacroDataObservation> observations,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(macroConnection);
        await db.OpenAsync(cancellationToken);
        await using var transaction = await db.BeginTransactionAsync(cancellationToken);

        await using var vintageCommand = db.CreateCommand();
        vintageCommand.Transaction = (SqliteTransaction)transaction;
        vintageCommand.CommandText = """
            INSERT INTO macro_vintages(series, observation_date, value, available_at, source)
            VALUES($series, $date, $value, $available, $source)
            ON CONFLICT(series, observation_date, available_at) DO UPDATE SET
                value=excluded.value, source=excluded.source
            WHERE macro_vintages.value<>excluded.value OR macro_vintages.source<>excluded.source;
            """;

        await using var currentCommand = db.CreateCommand();
        currentCommand.Transaction = (SqliteTransaction)transaction;
        currentCommand.CommandText = """
            INSERT INTO external_macro_observations(series, observation_date, value, ingested_at_utc)
            SELECT series, observation_date, value, $ingested FROM macro_vintages
            WHERE series=$series AND observation_date=$date
            ORDER BY available_at DESC LIMIT 1
            ON CONFLICT(series, observation_date) DO UPDATE SET
                value = excluded.value,
                ingested_at_utc = excluded.ingested_at_utc;
            """;

        var seriesParameter = vintageCommand.Parameters.Add("$series", SqliteType.Text);
        var dateParameter = vintageCommand.Parameters.Add("$date", SqliteType.Text);
        var valueParameter = vintageCommand.Parameters.Add("$value", SqliteType.Real);
        var availableParameter = vintageCommand.Parameters.Add("$available", SqliteType.Text);
        var sourceParameter = vintageCommand.Parameters.Add("$source", SqliteType.Text);

        var currentSeriesParameter = currentCommand.Parameters.Add("$series", SqliteType.Text);
        var currentDateParameter = currentCommand.Parameters.Add("$date", SqliteType.Text);
        var ingestedParameter = currentCommand.Parameters.Add("$ingested", SqliteType.Text);

        var observedAt = DateTimeOffset.UtcNow;
        var ingestedAt = observedAt.ToString("O", _inv);
        var newVintageRows = 0;

        foreach (var observation in observations)
        {
            await SqliteMacroSourceStore.AppendAsync(db, (SqliteTransaction)transaction, observation.Series, observation.ObservationDate,
                observation.Value, observation.AvailableAtUtc, observation.Source, observedAt, cancellationToken);
            var observationDate = observation.ObservationDate.ToString("yyyy-MM-dd", _inv);

            seriesParameter.Value = observation.Series;
            dateParameter.Value = observationDate;
            valueParameter.Value = observation.Value;
            availableParameter.Value = observation.AvailableAtUtc.ToString("O", _inv);
            sourceParameter.Value = observation.Source;
            newVintageRows += await vintageCommand.ExecuteNonQueryAsync(cancellationToken);

            currentSeriesParameter.Value = observation.Series;
            currentDateParameter.Value = observationDate;
            ingestedParameter.Value = ingestedAt;
            await currentCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return newVintageRows;
    }
    public async Task<int> PersistNewsAsync(IReadOnlyList<NewsCandidate> candidates, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(newsConnection);
        await db.OpenAsync(cancellationToken);
        await using var tx = await db.BeginTransactionAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.Transaction = (SqliteTransaction)tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO external_news_candidates (
                id, title, url, source, published_utc, first_seen_utc, search_query)
            VALUES (
                $id, $title, $url, $source, $pub, $seen, $q);
            """;
        var id = cmd.Parameters.Add("$id", SqliteType.Text);
        var title = cmd.Parameters.Add("$title", SqliteType.Text);
        var page = cmd.Parameters.Add("$url", SqliteType.Text);
        var source = cmd.Parameters.Add("$source", SqliteType.Text);
        var pub = cmd.Parameters.Add("$pub", SqliteType.Text);
        var seen = cmd.Parameters.Add("$seen", SqliteType.Text);
        var q = cmd.Parameters.Add("$q", SqliteType.Text);
        cmd.Prepare();
        int count = 0;
        foreach (var candidate in candidates)
        {
            var uri = new Uri(candidate.Url);
            var timestamp = DateTimeOffset.Parse(candidate.PublishedUtc, _inv);
            var firstSeen = DateTimeOffset.Parse(candidate.FirstSeenUtc, _inv);
            id.Value = candidate.Id;
            title.Value = candidate.Title;
            page.Value = candidate.Url;
            source.Value = candidate.Source;
            pub.Value = candidate.PublishedUtc;
            seen.Value = candidate.FirstSeenUtc;
            q.Value = candidate.Query;
            count += await cmd.ExecuteNonQueryAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace((string)title.Value))
            {
                await using var snapshot = db.CreateCommand();
                snapshot.Transaction = (SqliteTransaction)tx;
                snapshot.CommandText = """
                    INSERT OR IGNORE INTO document_snapshots
                    VALUES (
                        $id, $url, $text, $publisher, $published, $available, $available,
                        'live-collection', $hash, '[]', '[]', 'news-title');
                    """;
                var content = (string)title.Value;
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
                var snapshotParameters = new (string Name, object Value)[]
                {
                    ("$id", "gdelt-title:" + id.Value + ":" + hash),
                    ("$url", uri.AbsoluteUri),
                    ("$text", content),
                    ("$publisher", uri.Host),
                    ("$published", timestamp.ToString("O")),
                    ("$available", firstSeen.ToString("O")),
                    ("$hash", hash)
                };

                foreach (var parameter in snapshotParameters)
                {
                    snapshot.Parameters.AddWithValue(parameter.Name, parameter.Value);
                }

                await snapshot.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        await tx.CommitAsync(cancellationToken);
        return count;
    }
}
