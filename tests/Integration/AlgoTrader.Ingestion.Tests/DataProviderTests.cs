using System.Net;
using System.Text;
using AlgoTrader.Benchmark.Api.Controllers;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class DataProviderTests
{
    private const string CreateMarketBarsTableSql = """
        CREATE TABLE MarketBars (
            Symbol TEXT NOT NULL,
            TimestampUtc TEXT NOT NULL,
            Open REAL NOT NULL,
            High REAL NOT NULL,
            Low REAL NOT NULL,
            Close REAL NOT NULL,
            Volume REAL NOT NULL,
            Provider TEXT NOT NULL DEFAULT 'Unknown',
            PRIMARY KEY (Symbol, TimestampUtc)
        );
        """;

    [TestCase("06-06-2026", 2026, 6, 6)]
    [TestCase("2026-06-06", 2026, 6, 6)]
    public void TryParseQueryDate_AcceptsSupportedDateFormats(
        string value,
        int year,
        int month,
        int day)
    {
        var parsed = new DateOnly(year, month, day);

        Assert.That(
            DateParser.TryParse(value, new DateOnly(2019, 1, 1), out var actual),
            Is.True);
        Assert.That(actual, Is.EqualTo(parsed));
    }

    [Test]
    public void TryParseQueryDate_UsesDefaultWhenValueIsOmitted()
    {
        var defaultDate = new DateOnly(2019, 1, 1);

        Assert.That(DateParser.TryParse(null, defaultDate, out var actual), Is.True);
        Assert.That(actual, Is.EqualTo(defaultDate));
    }

    [Test]
    public void TryParseQueryDate_RejectsInvalidDate()
    {
        Assert.That(
            DateParser.TryParse("31-02-2026", new DateOnly(2019, 1, 1), out _),
            Is.False);
    }

    [Test]
    public void DefaultUniverse_ContainsConfiguredIndicesAndDiversificationProxies()
    {
        // Arrange
        var options = new DataHubOptions();

        // Act
        options.Validate();

        // Assert
        Assert.That(options.Assets
                .Where(asset => asset.AssetClass == "EquityETFProxy")
                .Select(asset => asset.Symbol),
            Is.EqualTo(new[] { "SPX", "NDX", "STOXX600", "NIKKEI225", "HSI" }));
        Assert.That(options.Assets
                .Where(asset => asset.AssetClass == "BondETF")
                .Select(asset => asset.Symbol),
            Is.EqualTo(new[] { "UST_SHORT", "UST_LONG" }));
        Assert.That(options.Assets
                .Where(asset => asset.AssetClass == "CommodityETF")
                .Select(asset => asset.Symbol),
            Is.EqualTo(new[] { "GOLD" }));
    }

    [Test]
    public void Validate_DuplicateStableSymbols_Throws()
    {
        // Arrange
        var options = new DataHubOptions
        {
            Assets = [Asset("SPX", "^spx"), Asset("spx", "^another")]
        };

        // Act / Assert
        Assert.That(options.Validate, Throws.TypeOf<InvalidOperationException>());
    }

    [Test]
    public void ParseDailyJson_MapsProviderTickerToStableSymbolAndOrdersBars()
    {
        const string json = """
            {
              "Meta Data": { "2. Symbol": "SPY" },
              "Time Series (Daily)": {
                "2024-01-03": {
                  "1. open": "104", "2. high": "106", "3. low": "103",
                  "4. close": "105", "5. volume": "1200"
                },
                "2024-01-02": {
                  "1. open": "100", "2. high": "105", "3. low": "99",
                  "4. close": "104", "5. volume": "1000"
                }
              }
            }
            """;
        var availableThrough = new DateTimeOffset(2024, 1, 4, 0, 0, 0, TimeSpan.Zero);

        var bars = AlphaVantageMarketDataProvider.ParseDailyJson(json, "SPX", availableThrough);

        Assert.That(bars, Has.Count.EqualTo(2));
        Assert.That(bars[0].Symbol, Is.EqualTo("SPX"));
        Assert.That(bars[0].Close, Is.EqualTo(104));
        Assert.That(bars[1].TimestampUtc, Is.GreaterThan(bars[0].TimestampUtc));
    }

    [Test]
    public void ParseDailyJson_ReportsProviderRateLimitResponse()
    {
        const string json = """{"Note":"API call frequency is limited."}""";

        Assert.That(
            () => AlphaVantageMarketDataProvider.ParseDailyJson(json, "SPX", DateTimeOffset.UtcNow),
            Throws.TypeOf<InvalidDataException>().With.Message.Contains("frequency is limited"));
    }

    [Test]
    public async Task GetDailyBarsAsync_RequestsCompactDailySeriesAndMapsStableSymbol()
    {
        var handler = new CapturingHandler(
            """
            {
              "Time Series (Daily)": {
                "2024-01-02": {
                  "1. open": "100",
                  "2. high": "105",
                  "3. low": "99",
                  "4. close": "104",
                  "5. volume": "1000"
                }
              }
            }
            """);
        using var client = new HttpClient(handler);
        var provider = new AlphaVantageMarketDataProvider(client, "test-key");

        var bars = await provider.GetDailyBarsAsync("SPX", "SPY", CancellationToken.None);

        Assert.That(handler.RequestUri!.Host, Is.EqualTo("www.alphavantage.co"));
        Assert.That(handler.RequestUri.Query, Does.Contain("function=TIME_SERIES_DAILY"));
        Assert.That(handler.RequestUri.Query, Does.Contain("symbol=SPY"));
        Assert.That(handler.RequestUri.Query, Does.Contain("outputsize=compact"));
        Assert.That(bars.Single().Symbol, Is.EqualTo("SPX"));
    }

    [Test]
    public void ParseObservations_PreservesVintageAvailabilityAndSkipsMissingValues()
    {
        // Arrange
        const string json = """
            {
              "observations": [
                {
                  "date": "2020-01-01",
                  "value": "1.2",
                  "realtime_start": "2020-02-01",
                  "realtime_end": "2020-02-28"
                },
                {
                  "date": "2020-01-01",
                  "value": "1.3",
                  "realtime_start": "2020-03-01",
                  "realtime_end": "9999-12-31"
                },
                {
                  "date": "2020-02-01",
                  "value": ".",
                  "realtime_start": "2020-03-01",
                  "realtime_end": "9999-12-31"
                }
              ]
            }
            """;

        // Act
        var observations = FredAlfredMacroDataProvider.ParseObservations(json, "CPIAUCSL");

        // Assert
        Assert.That(observations, Has.Count.EqualTo(2));
        Assert.That(observations[0].Value, Is.EqualTo(1.2));
        Assert.That(observations[0].AvailableAtUtc,
            Is.EqualTo(new DateTimeOffset(2020, 2, 2, 23, 59, 0, TimeSpan.Zero)));
        Assert.That(observations[1].Value, Is.EqualTo(1.3));
    }


    [Test]
    public void DefaultUniverse_MapsAllAssetsAcrossHistoricalAndWeeklyProviders()
    {
        var options = new DataHubOptions();
        options.Validate();
        Assert.That(options.Assets.All(asset =>
            asset.ProviderSymbols.ContainsKey("TwelveData")
            && asset.ProviderSymbols.ContainsKey("Alpaca")
            && asset.ProviderSymbols.ContainsKey("AlphaVantage")), Is.True);
        Assert.That(options.Assets.Single(asset => asset.Symbol == "STOXX600").ProviderSymbols["Alpaca"], Is.EqualTo("VGK"));
    }

    [Test]
    public void TwelveDataParser_MapsBatchedResponsesToStableSymbols()
    {
        const string json = """
            {
              "SPY": {
                "values": [
                  {
                    "datetime": "2024-01-02",
                    "open": "100",
                    "high": "102",
                    "low": "99",
                    "close": "101",
                    "volume": "1000"
                  }
                ]
              },
              "QQQ": {
                "values": [
                  {
                    "datetime": "2024-01-02",
                    "open": "200",
                    "high": "202",
                    "low": "199",
                    "close": "201",
                    "volume": "2000"
                  }
                ]
              }
            }
            """;
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var assets = new[]
        {
            new MarketDataAsset("SPX", "S&P 500 proxy", "USD", "US", "EquityETFProxy", new Dictionary<string,string> { ["TwelveData"]="SPY" }),
            new MarketDataAsset("NDX", "Nasdaq proxy", "USD", "US", "EquityETFProxy", new Dictionary<string,string> { ["TwelveData"]="QQQ" })
        };
        var bars = TwelveDataMarketHistoryProvider.ParseResponse(document.RootElement, assets, DateTimeOffset.UtcNow);
        Assert.That(bars.Select(bar => bar.Symbol), Is.EquivalentTo(new[] { "SPX", "NDX" }));
    }

    [Test]
    public void AlpacaParser_MapsMultiSymbolBarsToStableSymbols()
    {
        const string json = """{"bars":{"SPY":[{"t":"2024-01-02T05:00:00Z","o":100,"h":102,"l":99,"c":101,"v":1000}]}}""";
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var bars = AlpacaMarketHistoryProvider.ParseResponse(
            document.RootElement, new Dictionary<string,string> { ["SPY"]="SPX" });
        Assert.That(bars.Single().Symbol, Is.EqualTo("SPX"));
        Assert.That(bars.Single().Close, Is.EqualTo(101));
    }


    [Test]
    public async Task TwelveDataHistoryRequest_UsesBatchedSymbolsAndExclusiveEndForInclusiveScope()
    {
        const string json = """
            {
              "SPY": {
                "values": [
                  {
                    "datetime": "2024-01-02",
                    "open": "100",
                    "high": "102",
                    "low": "99",
                    "close": "101",
                    "volume": "1000"
                  }
                ]
              }
            }
            """;
        var handler = new CapturingHandler(json);
        using var client = new HttpClient(handler);
        var assets = Enumerable.Range(0, 8)
            .Select(index => new MarketDataAsset(
                $"asset-{index}",
                $"Asset {index}",
                "USD",
                "US",
                "EquityETFProxy",
                new Dictionary<string, string> { ["TwelveData"] = index == 0 ? "SPY" : $"ETF{index}" }))
            .ToArray();
        var provider = new TwelveDataMarketHistoryProvider(client, "test-key");

        var bars = await provider.GetDailyBarsAsync(
            new MarketHistoryRequest(assets, new DateOnly(2019, 1, 1), new DateOnly(2024, 1, 3)),
            CancellationToken.None);

        Assert.That(handler.RequestUri!.Host, Is.EqualTo("api.twelvedata.com"));
        Assert.That(handler.RequestUri.AbsolutePath, Is.EqualTo("/time_series"));
        Assert.That(handler.RequestUri.Query, Does.Contain("symbol=SPY%2CETF1"));
        Assert.That(handler.RequestUri.Query, Does.Contain("start_date=2019-01-01"));
        Assert.That(handler.RequestUri.Query, Does.Contain("end_date=2024-01-04"));
        Assert.That(handler.RequestUri.Query, Does.Contain("interval=1day"));
        Assert.That(handler.RequestUri.Query, Does.Contain("outputsize=5000"));
        Assert.That(bars.Single().Symbol, Is.EqualTo("asset-0"));
    }

    [Test]
    public async Task AlpacaHistoryRequest_UsesStockBarsEndpointIexFeedAndPaginationFields()
    {
        const string json = """{"bars":{"SPY":[{"t":"2024-01-02T05:00:00Z","o":100,"h":102,"l":99,"c":101,"v":1000}]}}""";
        var handler = new CapturingHandler(json);
        using var client = new HttpClient(handler);
        var asset = new MarketDataAsset(
            "SPX",
            "S&P 500 proxy",
            "USD",
            "US",
            "EquityETFProxy",
            new Dictionary<string, string> { ["Alpaca"] = "SPY" });
        var provider = new AlpacaMarketHistoryProvider(client, "key-id", "secret");

        var bars = await provider.GetDailyBarsAsync(
            new MarketHistoryRequest([asset], new DateOnly(2024, 1, 1), new DateOnly(2024, 1, 3)),
            CancellationToken.None);

        Assert.That(handler.RequestUri!.Host, Is.EqualTo("data.alpaca.markets"));
        Assert.That(handler.RequestUri.AbsolutePath, Is.EqualTo("/v2/stocks/bars"));
        Assert.That(handler.RequestUri.Query, Does.Contain("timeframe=1Day"));
        Assert.That(handler.RequestUri.Query, Does.Contain("feed=iex"));
        Assert.That(handler.RequestUri.Query, Does.Contain("adjustment=all"));
        Assert.That(handler.ApiKeyHeader, Is.EqualTo("key-id"));
        Assert.That(handler.SecretKeyHeader, Is.EqualTo("secret"));
        Assert.That(bars.Single().Symbol, Is.EqualTo("SPX"));
    }

    [Test]
    public async Task MarketHistorySynchronizer_AcceptsTradingDayCoverageAndNormalizesSameDayBars()
    {
        var databasePath = Path.Combine(
            Path.GetTempPath(),
            $"algotrader-market-history-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={databasePath}";

        try
        {
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = CreateMarketBarsTableSql;
                await command.ExecuteNonQueryAsync();
            }

            var historyStore = new SqliteHistoricalStore(connectionString);
            await historyStore.InitializeAsync();

            // Keep normalization within one window; long backfills have separate acceptance tests.
            var initialDate = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-1));
            var asset = new MarketDataAsset(
                "SPX",
                "S&P 500 ETF proxy",
                "USD",
                "United States",
                "EquityETFProxy",
                new Dictionary<string, string>
                {
                    ["TwelveData"] = "SPY",
                    ["Alpaca"] = "SPY"
                });
            var primary = new StubMarketHistoryProvider("TwelveData", request =>
            [
                Bar("SPX", initialDate.AddDays(1)),
                BarAt("SPX", request.To, new TimeOnly(4, 0)),
                BarAt("SPX", request.To, new TimeOnly(23, 0))
            ]);
            var fallback = new StubMarketHistoryProvider("Alpaca", _ => []);
            var repository = new AdoMarketBarRepository(
                connectionString,
                NullLogger<AdoMarketBarRepository>.Instance);

            var synchronizer = new MarketHistorySynchronizer(
                repository,
                historyStore,
                [asset],
                [primary, fallback],
                initialDate,
                NullLogger<MarketHistorySynchronizer>.Instance);

            var result = await synchronizer.SynchronizeAsync(CancellationToken.None);
            var storedBars = await repository.ReadAsync(
                "SPX",
                new DateTimeOffset(initialDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero),
                100,
                CancellationToken.None);

            Assert.That(result.ProcessedBars, Is.EqualTo(3));
            Assert.That(result.ProvidersUsed, Is.EqualTo(new[] { "TwelveData" }));
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.CoverageStatus, Is.EqualTo("partial"));
            Assert.That(result.Coverage!.Single().CoverageBasis, Is.EqualTo("inferred"));
            Assert.That(primary.CallCount, Is.EqualTo(1));
            Assert.That(fallback.CallCount, Is.Zero);
            Assert.That(storedBars, Has.Count.EqualTo(2));
            Assert.That(storedBars.Select(bar => bar.TimestampUtc.Date).Distinct().ToArray(), Has.Length.EqualTo(2));
            Assert.That(storedBars.All(bar => bar.Provider == "TwelveData"), Is.True);
            Assert.That(result.NewlyAddedRows, Is.EqualTo(2));
            Assert.That(result.NewlyAddedHistoricalRows, Is.EqualTo(2));

            var repeatedResult = await synchronizer.SynchronizeAsync(CancellationToken.None);
            Assert.That(repeatedResult.ProcessedBars, Is.Zero);
            Assert.That(repeatedResult.NewlyAddedRows, Is.Zero);
            Assert.That(repeatedResult.NewlyAddedHistoricalRows, Is.Zero);
            Assert.That(primary.CallCount, Is.EqualTo(1));
            Assert.That(fallback.CallCount, Is.Zero);

            var clearResult = await synchronizer.ClearAsync(CancellationToken.None);
            Assert.That(clearResult.MarketBarsDeleted, Is.EqualTo(2));
            Assert.That(clearResult.HistoricalBarsDeleted, Is.EqualTo(2));
            Assert.That(await repository.ReadAsync(
                "SPX",
                new DateTimeOffset(initialDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                DateTimeOffset.UtcNow,
                100,
                CancellationToken.None), Is.Empty);
            Assert.That(await historyStore.BarsAsync("SPX", DateTimeOffset.UtcNow, CancellationToken.None), Is.Empty);
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var path = databasePath + suffix;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }

    [Test]
    public async Task MarketHistorySynchronizer_RepairsMissingPeerSessionAndPersistsItOnce()
    {
        var databasePath = Path.Combine(
            Path.GetTempPath(),
            $"algotrader-market-gap-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={databasePath}";

        try
        {
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = CreateMarketBarsTableSql;
                await command.ExecuteNonQueryAsync();
            }

            var historyStore = new SqliteHistoricalStore(connectionString);
            await historyStore.InitializeAsync();
            var repository = new AdoMarketBarRepository(
                connectionString,
                NullLogger<AdoMarketBarRepository>.Instance);
            var targetDate = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-1));
            var firstDate = targetDate.AddDays(-4);
            var missingDate = targetDate.AddDays(-2);
            var calendarAssets = new[]
            {
                new MarketDataAsset(
                    "SPX",
                    "S&P 500 proxy",
                    "USD",
                    "US",
                    "ETF",
                    new Dictionary<string, string> { ["TwelveData"] = "SPY" },
                    "US_EQUITY",
                    firstDate),
                new MarketDataAsset(
                    "QQQ",
                    "Nasdaq-100 proxy",
                    "USD",
                    "US",
                    "ETF",
                    new Dictionary<string, string> { ["TwelveData"] = "QQQ" },
                    "US_EQUITY",
                    firstDate)
            };
            await repository.UpsertAsync(
                [
                    Bar("SPX", firstDate),
                    Bar("SPX", missingDate),
                    Bar("SPX", targetDate),
                    Bar("QQQ", firstDate),
                    Bar("QQQ", targetDate)
                ],
                CancellationToken.None);

            MarketHistoryRequest? capturedRequest = null;
            var provider = new StubMarketHistoryProvider("TwelveData", request =>
            {
                capturedRequest = request;
                return [Bar("QQQ", missingDate)];
            });
            var synchronizer = new MarketHistorySynchronizer(
                repository,
                historyStore,
                calendarAssets,
                [provider],
                firstDate,
                NullLogger<MarketHistorySynchronizer>.Instance);

            var result = await synchronizer.SynchronizeAsync(CancellationToken.None);
            var repaired = await repository.ReadAsync(
                "QQQ",
                new DateTimeOffset(missingDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                new DateTimeOffset(missingDate.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero),
                10,
                CancellationToken.None);
            var rerun = await synchronizer.SynchronizeAsync(CancellationToken.None);

            var observedRequest = capturedRequest
                ?? throw new AssertionException("The provider was not called for the missing session.");
            Assert.That(observedRequest.From, Is.EqualTo(missingDate));
            Assert.That(observedRequest.Assets.Select(asset => asset.Id), Is.EqualTo(new[] { "QQQ" }));
            Assert.That(result.NewlyAddedRows, Is.EqualTo(1));
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Coverage!.Single(item => item.Symbol == "QQQ").IsComplete, Is.False);
            Assert.That(result.Coverage!.Single(item => item.Symbol == "QQQ").CoverageBasis, Is.EqualTo("inferred"));
            Assert.That(repaired, Has.Count.EqualTo(1));
            Assert.That(rerun.NewlyAddedRows, Is.Zero);
            Assert.That(provider.CallCount, Is.EqualTo(1));
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var path = databasePath + suffix;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }

    [Test]
    public async Task MarketHistorySynchronizer_DoesNotRefetchExistingCoverageAcrossDifferentMarketCalendars()
    {
        var databasePath = Path.Combine(
            Path.GetTempPath(),
            $"algotrader-market-coverage-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={databasePath}";

        try
        {
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE MarketBars (
                        Symbol TEXT NOT NULL,
                        TimestampUtc TEXT NOT NULL,
                        Open REAL NOT NULL,
                        High REAL NOT NULL,
                        Low REAL NOT NULL,
                        Close REAL NOT NULL,
                        Volume REAL NOT NULL,
                        Provider TEXT NOT NULL DEFAULT 'Unknown',
                        PRIMARY KEY (Symbol, TimestampUtc)
                    );
                    """;
                await command.ExecuteNonQueryAsync();
            }

            var historyStore = new SqliteHistoricalStore(connectionString);
            await historyStore.InitializeAsync();
            var repository = new AdoMarketBarRepository(
                connectionString,
                NullLogger<AdoMarketBarRepository>.Instance);
            var targetDate = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-1));
            var storedBars = new[]
            {
                Bar("ASIA", new DateOnly(2019, 1, 2)) with { Provider = "TwelveData" },
                Bar("ASIA", targetDate) with { Provider = "TwelveData" },
                Bar("US", new DateOnly(2020, 1, 2)) with { Provider = "TwelveData" },
                Bar("US", new DateOnly(2020, 1, 3)) with { Provider = "TwelveData" },
                Bar("US", targetDate) with { Provider = "TwelveData" }
            };
            await repository.UpsertAsync(storedBars, CancellationToken.None);

            var assets = new[]
            {
                new MarketDataAsset(
                    "ASIA",
                    "Asian market",
                    "JPY",
                    "Asia",
                    "EquityETFProxy",
                    new Dictionary<string, string>
                    {
                        ["TwelveData"] = "ASIA",
                        ["Alpaca"] = "ASIA"
                    },
                    "ASIA",
                    new DateOnly(2019, 1, 2)),
                new MarketDataAsset(
                    "US",
                    "US market",
                    "USD",
                    "United States",
                    "EquityETFProxy",
                    new Dictionary<string, string>
                    {
                        ["TwelveData"] = "US",
                        ["Alpaca"] = "US"
                    },
                    "US",
                    new DateOnly(2020, 1, 2))
            };
            var primary = new StubMarketHistoryProvider("TwelveData", _ => []);
            var fallback = new StubMarketHistoryProvider("Alpaca", _ => []);
            var synchronizer = new MarketHistorySynchronizer(
                repository,
                historyStore,
                assets,
                [primary, fallback],
                new DateOnly(2015, 1, 1),
                NullLogger<MarketHistorySynchronizer>.Instance);

            var result = await synchronizer.SynchronizeAsync(CancellationToken.None);

            Assert.That(result.ProcessedBars, Is.Zero);
            Assert.That(result.NewlyAddedRows, Is.Zero);
            Assert.That(result.Errors, Is.Empty);
            Assert.That(primary.CallCount, Is.Zero);
            Assert.That(fallback.CallCount, Is.Zero);
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var path = databasePath + suffix;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }


    [Test]
    public async Task MarketHistorySynchronizer_ContinuesToFallbackAfterProviderFailure()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"algotrader-provider-fallback-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={databasePath}";
        try
        {
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = CreateMarketBarsTableSql;
                await command.ExecuteNonQueryAsync();
            }

            var historyStore = new SqliteHistoricalStore(connectionString);
            await historyStore.InitializeAsync();
            var targetDate = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-1));
            var asset = new MarketDataAsset(
                "SPX",
                "S&P 500 proxy",
                "USD",
                "US",
                "ETF",
                new Dictionary<string, string>
                {
                    ["Primary"] = "SPY",
                    ["Backup"] = "SPY"
                },
                "US_EQUITY",
                targetDate);
            var primary = new StubMarketHistoryProvider("Primary", _ =>
                throw new HttpRequestException("temporary provider outage"));
            var fallback = new StubMarketHistoryProvider("Backup", _ => [Bar("SPX", targetDate)]);
            var repository = new AdoMarketBarRepository(
                connectionString,
                NullLogger<AdoMarketBarRepository>.Instance);
            var synchronizer = new MarketHistorySynchronizer(
                repository,
                historyStore,
                [asset],
                [primary, fallback],
                targetDate,
                NullLogger<MarketHistorySynchronizer>.Instance);

            var result = await synchronizer.SynchronizeAsync(CancellationToken.None);
            var stored = await repository.ReadAsync(
                "SPX",
                new DateTimeOffset(targetDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                new DateTimeOffset(targetDate.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero),
                10,
                CancellationToken.None);

            Assert.That(primary.CallCount, Is.EqualTo(1));
            Assert.That(fallback.CallCount, Is.EqualTo(1));
            Assert.That(result.ProvidersUsed, Is.EqualTo(new[] { "Backup" }));
            Assert.That(result.Errors, Has.Some.Contains("Primary: HttpRequestException"));
            Assert.That(result.Errors, Has.None.Contains("temporary provider outage"));
            Assert.That(result.Coverage!.Single().IsComplete, Is.False);
            Assert.That(result.CoverageStatus, Is.EqualTo("partial"));
            Assert.That(stored, Has.Count.EqualTo(1));
            Assert.That(stored[0].Provider, Is.EqualTo("Backup"));
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var pathToDelete = databasePath + suffix;
                if (File.Exists(pathToDelete))
                {
                    File.Delete(pathToDelete);
                }
            }
        }
    }

    [Test]
    public async Task MarketHistorySynchronizer_ReportsAssetsWithoutProviderMappings()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"algotrader-unmapped-asset-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={databasePath}";
        try
        {
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = CreateMarketBarsTableSql;
                await command.ExecuteNonQueryAsync();
            }

            var historyStore = new SqliteHistoricalStore(connectionString);
            await historyStore.InitializeAsync();
            var targetDate = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-1));
            var asset = new MarketDataAsset(
                "SPX",
                "S&P 500 proxy",
                "USD",
                "US",
                "ETF",
                new Dictionary<string, string>(),
                "US_EQUITY",
                targetDate);
            var provider = new StubMarketHistoryProvider("TwelveData", _ => []);
            var synchronizer = new MarketHistorySynchronizer(
                new AdoMarketBarRepository(connectionString, NullLogger<AdoMarketBarRepository>.Instance),
                historyStore,
                [asset],
                [provider],
                targetDate,
                NullLogger<MarketHistorySynchronizer>.Instance);

            var result = await synchronizer.SynchronizeAsync(CancellationToken.None);

            Assert.That(provider.CallCount, Is.Zero);
            Assert.That(result.ProcessedBars, Is.Zero);
            Assert.That(result.Errors, Has.Some.Contains("No configured historical provider supplied complete bars for: SPX"));
            Assert.That(result.Coverage!.Single().IsComplete, Is.False);
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var pathToDelete = databasePath + suffix;
                if (File.Exists(pathToDelete))
                {
                    File.Delete(pathToDelete);
                }
            }
        }
    }

    private static MarketBarInput Bar(string symbol, DateOnly date)
    {
        return BarAt(symbol, date, new TimeOnly(23, 0));
    }

    private static MarketBarInput BarAt(string symbol, DateOnly date, TimeOnly time)
    {
        var timestamp = new DateTimeOffset(date.ToDateTime(time), TimeSpan.Zero);
        return new MarketBarInput(symbol, timestamp, 100, 101, 99, 100, 1_000);
    }

    [Test]
    public async Task AlphaVantageWeeklyHistory_UsesWeeklyEndpointAndParsesOhlcv()
    {
        const string json = """
            {
              "Weekly Time Series": {
                "2024-01-05": {
                  "1. open": "100",
                  "2. high": "102",
                  "3. low": "99",
                  "4. close": "101",
                  "5. volume": "5000"
                }
              }
            }
            """;
        var handler = new CapturingHandler(json);
        using var client = new HttpClient(handler);
        var provider = new AlphaVantageWeeklyProvider(client, "test-key");
        var asset = new MarketDataAsset(
            "SPX",
            "S&P 500 proxy",
            "USD",
            "US",
            "EquityETFProxy",
            new Dictionary<string, string> { ["AlphaVantage"] = "SPY" });

        var bars = await provider.GetWeeklyBarsAsync(asset, CancellationToken.None);

        Assert.That(handler.RequestUri!.Host, Is.EqualTo("www.alphavantage.co"));
        Assert.That(handler.RequestUri.Query, Does.Contain("function=TIME_SERIES_WEEKLY"));
        Assert.That(handler.RequestUri.Query, Does.Contain("symbol=SPY"));
        Assert.That(handler.RequestUri.Query, Does.Not.Contain("interval="));
        Assert.That(bars.Single().Symbol, Is.EqualTo("SPX"));
        Assert.That(bars.Single().Close, Is.EqualTo(101));
        Assert.That(bars.Single().Volume, Is.EqualTo(5000));
        Assert.That(bars.Single().TimestampUtc, Is.EqualTo(
            new DateTimeOffset(2024, 1, 5, 23, 0, 0, TimeSpan.Zero)));
    }

    private sealed class StubMarketHistoryProvider(
        string name,
        Func<MarketHistoryRequest, IReadOnlyList<MarketBarInput>> getBars) : IMarketHistoryProvider
    {
        public string Name => name;

        public int CallCount { get; private set; }

        public Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(
            MarketHistoryRequest request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(getBars(request));
        }
    }

    private sealed class CapturingHandler(string json) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }

        public string? ApiKeyHeader { get; private set; }

        public string? SecretKeyHeader { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            ApiKeyHeader = request.Headers.TryGetValues("APCA-API-KEY-ID", out var keyValues) ? keyValues.Single() : null;
            SecretKeyHeader = request.Headers.TryGetValues("APCA-API-SECRET-KEY", out var secretValues) ? secretValues.Single() : null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class DateParser : BenchmarkControllerBase
    {
        public static bool TryParse(string? value, DateOnly defaultValue, out DateOnly date)
        {
            return TryParseQueryDate(value, defaultValue, out date);
        }
    }

    private static DataHubAssetOptions Asset(string symbol, string providerSymbol)
    {
        return new DataHubAssetOptions
        {
            Symbol = symbol,
            Name = symbol,
            Region = "Test",
            Currency = "USD",
            ProviderSymbols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["AlphaVantage"] = providerSymbol
            }
        };
    }
}

