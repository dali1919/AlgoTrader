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

namespace AlgoTrader.HostV6;

public sealed class ExternalDataHub(
    HttpClient http,
    DataHubOptions options,
    IEnumerable<IMacroDataProvider> macroDataProviders,
    MarketHistorySynchronizer marketHistorySynchronizer,
    IFedRssDocumentSynchronizer fedRssSynchronizer,
    ILogger<ExternalDataHub> log, IDataHubStore store)
{
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly IMacroDataProvider _macroDataProvider = ResolveProvider(macroDataProviders, options.MacroDataProvider);
    private static readonly CultureInfo _inv = CultureInfo.InvariantCulture;
    public Task InitializeAsync(CancellationToken cancellationToken) => store.InitializeAsync(cancellationToken);

    public async Task<DataSyncReport> SynchronizeAsync(CancellationToken cancellationToken)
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

            macro = await SynchronizeMacroSeriesAsync(errors, cancellationToken);

            foreach (var query in options.NewsQueries.Take(10))
            {
                try
                {
                    news += await ImportGdeltAsync(query, cancellationToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    log.LogWarning("News discovery failed for {Query}: {ErrorType}", query, e.GetType().Name);
                    errors.Add($"GDELT {query}: {e.GetType().Name}");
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
                log.LogWarning("Fed RSS synchronization failed: {ErrorType}", exception.GetType().Name);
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
                newVintageRows += await store.PersistMacroAsync(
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



    private async Task<int> ImportGdeltAsync(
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

        var candidates = new List<NewsCandidate>();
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

            var candidateId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
            var articleTitle = Get(article, "title");
            candidates.Add(new(candidateId, articleTitle[..Math.Min(articleTitle.Length, 500)], uri.AbsoluteUri,
                Get(article, "domain"), timestamp.ToString("O"), firstSeen.ToString("O"), query));
        }
        return await store.PersistNewsAsync(candidates, cancellationToken);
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
