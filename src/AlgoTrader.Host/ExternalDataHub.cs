using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using AlgoTrader.Application;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class ExternalDataHub(
    HttpClient http,
    DataHubOptions options,
    IEnumerable<IMacroDataProvider> macroDataProviders,
    MarketHistorySynchronizer marketHistorySynchronizer,
    IFedRssDocumentSynchronizer fedRssSynchronizer,
    ILogger<ExternalDataHub> log, SpecialistDatabaseOptions? persistence = null)
{
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly IMacroDataProvider _macroDataProvider = ResolveProvider(macroDataProviders, options.MacroDataProvider);
    private static readonly CultureInfo _inv = CultureInfo.InvariantCulture;
    public async Task InitializeAsync(string connection, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS external_news_candidates (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                url TEXT NOT NULL,
                source TEXT NOT NULL,
                published_utc TEXT NOT NULL,
                first_seen_utc TEXT NOT NULL,
                search_query TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS external_macro_observations (
                series TEXT NOT NULL,
                observation_date TEXT NOT NULL,
                value REAL NOT NULL,
                ingested_at_utc TEXT NOT NULL,
                PRIMARY KEY (series, observation_date)
            );

            CREATE TABLE IF NOT EXISTS macro_vintages (
                series TEXT NOT NULL,
                observation_date TEXT NOT NULL,
                value REAL NOT NULL,
                available_at TEXT NOT NULL,
                source TEXT NOT NULL,
                PRIMARY KEY (series, observation_date, available_at)
            );

            CREATE INDEX IF NOT EXISTS idx_news_seen
                ON external_news_candidates(first_seen_utc);
            """;
        var isMacro = persistence is null || new SqliteConnectionStringBuilder(connection).DataSource
            == new SqliteConnectionStringBuilder(persistence.Connection(AlgoTrader.Persistence.PersistenceDomain.Macro)).DataSource;
        if (persistence is not null)
        {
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
        }
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (isMacro)
        {
            await new SqliteMacroSourceStore(connection).InitializeAsync(cancellationToken);
        }
    }

    public async Task<DataSyncReport> SynchronizeAsync(string connection, CancellationToken cancellationToken)
    {
        if (!await _syncGate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("Data synchronization already running");
        }

        var start = DateTimeOffset.UtcNow;
        var errors = new List<string>();
        var bars = 0;
        var macro = 0;
        var news = 0;
        var fedDocuments = 0;
        try
        {
            options.Validate();

            var marketResult = await marketHistorySynchronizer.SynchronizeAsync(cancellationToken);
            bars = marketResult.ProcessedBars;
            errors.AddRange(marketResult.Errors);

            macro = await SynchronizeMacroSeriesAsync(persistence?.Connection(AlgoTrader.Persistence.PersistenceDomain.Macro) ?? connection, errors, cancellationToken);

            foreach (var query in options.NewsQueries.Take(10))
            {
                try
                {
                    news += await ImportGdeltAsync(persistence?.Connection(AlgoTrader.Persistence.PersistenceDomain.News) ?? connection, query, cancellationToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    log.LogWarning(e, "News discovery failed for {Query}", query);
                    errors.Add($"GDELT {query}: {e.Message}");
                }
            }

            try
            {
                var fedResult = await fedRssSynchronizer.SynchronizeAsync(cancellationToken);
                fedDocuments = fedResult.NewDocuments + fedResult.RefreshedDocuments;
                errors.AddRange(fedResult.Errors);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                log.LogWarning(exception, "Fed RSS synchronization failed");
                errors.Add($"Fed RSS: {exception.GetType().Name}");
            }

            return new(start, DateTimeOffset.UtcNow, bars, macro, news, errors.ToArray(), fedDocuments);
        }
        finally
        {
            _syncGate.Release();
        }
    }

    public async Task<MacroDataSyncReport> SynchronizeMacroAsync(
        string connection,
        CancellationToken cancellationToken)
    {
        if (!await _syncGate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("Data synchronization already running");
        }

        var startedAt = DateTimeOffset.UtcNow;
        var errors = new List<string>();
        var newVintageRows = 0;

        try
        {
            options.Validate();
            newVintageRows = await SynchronizeMacroSeriesAsync(
                persistence?.Connection(AlgoTrader.Persistence.PersistenceDomain.Macro) ?? connection,
                errors,
                cancellationToken);

            return new MacroDataSyncReport(
                startedAt,
                DateTimeOffset.UtcNow,
                newVintageRows,
                errors.ToArray());
        }
        finally
        {
            _syncGate.Release();
        }
    }

    public Task<MarketHistorySyncResult> BootstrapMarketHistoryAsync(CancellationToken cancellationToken)
    {
        options.Validate();
        return marketHistorySynchronizer.SynchronizeAsync(cancellationToken);
    }

    private static string GetProviderSymbol(
        DataHubAssetOptions asset,
        string providerName)
    {
        var mapping = asset.ProviderSymbols.FirstOrDefault(entry =>
            string.Equals(entry.Key, providerName, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(mapping.Value))
        {
            throw new InvalidOperationException($"No symbol mapping is configured for provider {providerName}");
        }

        return mapping.Value;
    }

    private static TProvider ResolveProvider<TProvider>(
        IEnumerable<TProvider> providers,
        string providerName)
        where TProvider : IDataProvider
    {
        var matches = providers
            .Where(provider => string.Equals(provider.Name, providerName, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new InvalidOperationException($"No data provider named {providerName} is registered"),
            _ => throw new InvalidOperationException($"More than one data provider named {providerName} is registered")
        };
    }

    private async Task<int> SynchronizeMacroSeriesAsync(
        string connection,
        List<string> errors,
        CancellationToken cancellationToken)
    {
        var newVintageRows = 0;

        foreach (var series in options.FredSeries.Take(30))
        {
            try
            {
                var observations = await _macroDataProvider.GetObservationsAsync(
                    series,
                    cancellationToken);
                newVintageRows += await PersistMacroObservationsAsync(
                    connection,
                    observations,
                    cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                log.LogWarning(
                    "Macro ingestion failed for {Series} from {Provider}: {ErrorType}",
                    series,
                    options.MacroDataProvider,
                    exception.GetType().Name);
                errors.Add($"{options.MacroDataProvider} {series}: {exception.GetType().Name}");
            }
        }

        return newVintageRows;
    }

    private static async Task<int> PersistMacroObservationsAsync(
        string connection,
        IReadOnlyList<MacroDataObservation> observations,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var transaction = await db.BeginTransactionAsync(cancellationToken);

        await using var vintageCommand = db.CreateCommand();
        vintageCommand.Transaction = (SqliteTransaction)transaction;
        vintageCommand.CommandText = """
            INSERT OR IGNORE INTO macro_vintages(series, observation_date, value, available_at, source)
            VALUES($series, $date, $value, $available, $source);
            """;

        await using var currentCommand = db.CreateCommand();
        currentCommand.Transaction = (SqliteTransaction)transaction;
        currentCommand.CommandText = """
            INSERT INTO external_macro_observations(series, observation_date, value, ingested_at_utc)
            VALUES($series, $date, $value, $ingested)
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
        var currentValueParameter = currentCommand.Parameters.Add("$value", SqliteType.Real);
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
            currentValueParameter.Value = observation.Value;
            ingestedParameter.Value = ingestedAt;
            await currentCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return newVintageRows;
    }

    private async Task<int> ImportGdeltAsync(
        string connection,
        string query,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > 100)
        {
            throw new ArgumentException("Invalid news query");
        }

        var requestUrl = string.Join(
            "&",
            "https://api.gdeltproject.org/api/v2/doc/doc?query="
                + Uri.EscapeDataString(query),
            "mode=ArtList",
            "format=json",
            $"maxrecords={Math.Clamp(options.MaxNewsPerQuery, 1, 100)}",
            "sort=DateDesc");

        using var response = await http.GetAsync(
            requestUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > 2_000_000)
        {
            throw new InvalidDataException("GDELT payload exceeds size cap");
        }

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var payload = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (payload.Length + read > 2_000_000)
            {
                throw new InvalidDataException("GDELT payload exceeds size cap");
            }

            await payload.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        using var doc = JsonDocument.Parse(payload.ToArray());
        if (!doc.RootElement.TryGetProperty("articles", out var articles)
            || articles.ValueKind != JsonValueKind.Array)
        {
            return 0;
        }

        await using var db = new SqliteConnection(connection);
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
        foreach (var article in articles.EnumerateArray().Take(Math.Clamp(options.MaxNewsPerQuery, 1, 100)))
        {
            var link = Get(article, "url");
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            {
                continue;
            }

            var published = Get(article, "seendate");
            var firstSeen = DateTimeOffset.UtcNow;
            if (!DateTimeOffset.TryParseExact(
                    published,
                    "yyyyMMdd'T'HHmmss'Z'",
                    _inv,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var timestamp)
                || timestamp > firstSeen)
            {
                continue;
            }

            id.Value = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
            var articleTitle = Get(article, "title");
            title.Value = articleTitle[..Math.Min(articleTitle.Length, 500)];
            page.Value = uri.AbsoluteUri;
            source.Value = Get(article, "domain");
            pub.Value = timestamp.ToString("O");
            seen.Value = firstSeen.ToString("O");
            q.Value = query;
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

    private static string Get(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var value)
            || value.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        return value.GetString() ?? string.Empty;
    }
}
