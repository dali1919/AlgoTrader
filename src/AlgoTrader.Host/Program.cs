using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Prediction;
using AlgoTrader.Quant;
using AlgoTrader.Trading;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;

namespace AlgoTrader.Host;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            var builder = WebApplication.CreateBuilder(args);
            builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
            builder.Configuration.AddEnvironmentVariables();
            builder.Services.Configure<ResearchOptions>(builder.Configuration.GetSection("Research"));
            var settings = builder.Configuration.GetSection("Research").Get<ResearchOptions>() ?? new();
            // Industrial persistence: EF Core transactional metadata + ADO.NET OHLCV bulk path.
            var industrialPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settings.DatabasePath))!, "algtrader-industrial.db");
            Directory.CreateDirectory(Path.GetDirectoryName(industrialPath)!);
            var industrialConnection = "Data Source=" + industrialPath + ";Cache=Shared;Default Timeout=30";
            builder.Services.AddDbContextFactory<TradingDbContext>(o => o.UseSqlite(industrialConnection));
            builder.Services.AddSingleton<EfTradingRepository>();
            builder.Services.AddSingleton(sp => new AdoMarketBarRepository(industrialConnection, sp.GetRequiredService<ILogger<AdoMarketBarRepository>>()));
            builder.Services.AddHostedService<OutboxDispatcher>();
            builder.Services.AddHealthChecks()
                .AddCheck<TradingDbHealthCheck>("trading-database")
                .AddCheck<BudgetHealthCheck>("budget");
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("v1", new OpenApiInfo { Title = "AlgoTrader API", Version = "v1" });
                options.AddSecurityDefinition("AdminToken", new OpenApiSecurityScheme
                {
                    Description = "Admin API key. Enter the value of ALGOTRADER_ADMIN_TOKEN without a Bearer prefix.",
                    Name = "X-Admin-Token",
                    In = ParameterLocation.Header,
                    Type = SecuritySchemeType.ApiKey
                });
                options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("AdminToken", document)] = []
                });
            });
            builder.Logging.AddJsonConsole(o => o.IncludeScopes = true);
            var db = new SqliteStore(settings.DatabasePath)
            {
                MonthlyLimitUsd = settings.MonthlyBudgetUsd,
                DailyLimitUsd = settings.DailyBudgetUsd
            };
            await db.InitializeAsync(CancellationToken.None);
            builder.Services.AddSingleton(db);
            builder.Services.AddSingleton<IRepository>(db);
            builder.Services.AddSingleton<IBudgetGuard>(db);
            builder.Services.AddHttpClient("external", c =>
            {
                c.Timeout = TimeSpan.FromSeconds(20);
                c.DefaultRequestHeaders.UserAgent.ParseAdd("AlgoTrader-Research/0.1");
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
            builder.Services.AddSingleton<IWebSearch>(sp =>
            {
                var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient("external");
                return settings.SearchProvider.Equals("brave", StringComparison.OrdinalIgnoreCase) ? new BraveSearch(http, Environment.GetEnvironmentVariable("BRAVE_API_KEY") ?? "") : new RssSearch(http);
            });
            builder.Services.AddSingleton<IWebDocumentFetcher>(sp => new SafePageFetcher(sp.GetRequiredService<IHttpClientFactory>().CreateClient("external")));
            builder.Services.AddSingleton<IAiExtractor>(sp => new OpenAiExtractor(sp.GetRequiredService<IHttpClientFactory>().CreateClient("external"), Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? "", settings.OpenAiModel, settings.InputCostPerMillionUsd, settings.OutputCostPerMillionUsd));
            var filterOptions = builder.Configuration.GetSection("DocumentFilter").Get<DocumentFilterOptions>() ?? new();
            builder.Services.AddSingleton(filterOptions);
            builder.Services.AddSingleton<DocumentPreFilter>();
            builder.Services.AddSingleton(new MonthlyDocumentQuota("Data Source=" + settings.DatabasePath, filterOptions));
            builder.Services.AddSingleton<IMonthlyDocumentQuota>(sp => sp.GetRequiredService<MonthlyDocumentQuota>());
            builder.Services.AddSingleton<IExtractionCache>(new SqliteExtractionCache("Data Source=" + settings.DatabasePath));
            builder.Services.AddSingleton<DocumentAnalysisService>();
            builder.Services.AddSingleton(new ResearchArchive(industrialConnection));
            builder.Services.AddSingleton(new MacroVintageStore(industrialConnection));
            builder.Services.AddSingleton<IAnalyzedDocumentSink, AnalyzedDocumentSink>();
            builder.Services.AddSingleton<ResearchPipeline>();
            builder.Services.AddSingleton<AutonomousResearchAgent>();
            builder.Services.AddHostedService<ResearchWorker>();
            // V6: public-data adapters are opt-in and read-only. DataHub uses the same transactional OHLCV store.
            var dataHubOptions = builder.Configuration.GetSection("DataHub").Get<DataHubOptions>() ?? new();
            dataHubOptions.ApplyDefaults();
            builder.Services.AddSingleton(dataHubOptions);
            builder.Services.AddHttpClient("data-hub", c =>
            {
                c.Timeout = TimeSpan.FromSeconds(45);
                c.DefaultRequestHeaders.UserAgent.ParseAdd("AlgoTrader-DataHub/1.0 (research)");
            }).AddHttpMessageHandler(() => new SafeGetRetryHandler());
            builder.Logging.AddFilter("System.Net.Http.HttpClient.data-hub", LogLevel.Warning);
            builder.Services.AddHttpClient("market-data", client =>
            {
                client.Timeout = TimeSpan.FromMinutes(3);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("AlgoTrader-MarketData/1.0 (research)");
            });
            builder.Services.AddSingleton<IMarketHistoryProvider>(sp =>
                new TwelveDataMarketHistoryProvider(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient("market-data"),
                    builder.Configuration["TWELVEDATA_API_KEY"] ?? string.Empty,
                    sp.GetRequiredService<ILogger<TwelveDataMarketHistoryProvider>>()));
            builder.Services.AddSingleton<IMarketHistoryProvider>(sp =>
                new AlpacaMarketHistoryProvider(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient("market-data"),
                    builder.Configuration["ALPACA_API_KEY_ID"] ?? string.Empty,
                    builder.Configuration["ALPACA_API_SECRET_KEY"] ?? string.Empty,
                    sp.GetRequiredService<ILogger<AlpacaMarketHistoryProvider>>()));
            var marketDataAssets = dataHubOptions.Assets.Select(asset => asset.ToMarketDataAsset()).ToArray();
            builder.Services.AddSingleton<IReadOnlyList<MarketDataAsset>>(marketDataAssets);
            builder.Services.AddSingleton(sp => new MarketHistorySynchronizer(
                sp.GetRequiredService<AdoMarketBarRepository>(),
                sp.GetRequiredService<HistoricalSqliteStore>(),
                marketDataAssets,
                sp.GetServices<IMarketHistoryProvider>(),
                dataHubOptions.InitialHistoryStart,
                sp.GetRequiredService<ILogger<MarketHistorySynchronizer>>()));
            builder.Services.AddSingleton<IMarketDataProvider>(sp =>
                new AlphaVantageMarketDataProvider(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient("data-hub"),
                    builder.Configuration["ALPHAVANTAGE_API_KEY"] ?? string.Empty));
            builder.Services.AddSingleton<IMacroDataProvider>(sp =>
                new FredAlfredMacroDataProvider(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient("data-hub"),
                    Environment.GetEnvironmentVariable("FRED_API_KEY") ?? string.Empty));
            builder.Services.AddSingleton(sp => new ExternalDataHub(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("data-hub"),
                dataHubOptions,
                sp.GetServices<IMacroDataProvider>(),
                sp.GetRequiredService<MarketHistorySynchronizer>(),
                sp.GetRequiredService<ILogger<ExternalDataHub>>()));
            builder.Services.AddHostedService<DataHubWorker>();
            // Public historical documentary adapters, disabled until an operator explicitly invokes the protected API.
            builder.Services.AddSingleton(sp => new HistoricalDocumentAdapters(sp.GetRequiredService<IHttpClientFactory>().CreateClient("data-hub"), industrialConnection, sp.GetRequiredService<ILogger<HistoricalDocumentAdapters>>()));
            builder.Services.AddSingleton(sp => new CommonCrawlWarcReader(sp.GetRequiredService<IHttpClientFactory>().CreateClient("data-hub"), industrialConnection, sp.GetRequiredService<ILogger<CommonCrawlWarcReader>>()));
            builder.Services.AddSingleton(sp => new DiscoveryOrchestrator(sp.GetRequiredService<ResearchArchive>(), industrialConnection, sp.GetRequiredService<DataHubOptions>()));
            var historicalDb = new HistoricalSqliteStore("Data Source=" + settings.DatabasePath);
            await historicalDb.InitializeAsync();
            builder.Services.AddSingleton(historicalDb);
            var dataHubConnection = industrialConnection;
            builder.Configuration["DataHub:ConnectionString"] = dataHubConnection;
            var configStore = new StrategyConfigurationStore("Data Source=" + settings.DatabasePath);
            await configStore.InitializeAsync();
            var stateStore = new PositionStateStore("Data Source=" + settings.DatabasePath);
            await stateStore.InitializeAsync();
            var predictionStore = new PredictionSqliteStore(industrialConnection);
            builder.Services.AddSingleton(predictionStore);
            var app = builder.Build();
            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI();
            }
            await app.Services.GetRequiredService<MonthlyDocumentQuota>().InitializeAsync(CancellationToken.None);
            // The industrial DB is separate from the legacy SQLite schema to prevent EF EnsureCreated conflicts.
            await using (var initScope = app.Services.CreateAsyncScope())
            {
                var factory = initScope.ServiceProvider.GetRequiredService<IDbContextFactory<TradingDbContext>>();
                await using var tradingDb = await factory.CreateDbContextAsync();
                await DatabaseBootstrap.InitializeAsync(tradingDb, CancellationToken.None);
                await tradingDb.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
                await tradingDb.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=30000;");
            }

            await predictionStore.InitializeAsync(CancellationToken.None);
            await app.Services.GetRequiredService<ExternalDataHub>().InitializeAsync(dataHubConnection, CancellationToken.None);
            await app.Services.GetRequiredService<HistoricalDocumentAdapters>().InitializeAsync(CancellationToken.None);
            await app.Services.GetRequiredService<ResearchArchive>().InitializeAsync(CancellationToken.None);
            app.MapGet("/api/macro/vintages", async (string series, DateTimeOffset asOf, MacroVintageStore store, CancellationToken cancellationToken) => Results.Ok(await store.ReadAsync(series, asOf, cancellationToken))).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/discovery/portfolio", (ResearchPortfolioRequest request) =>
            {
                if (!request.TradablePricesConfirmed || string.IsNullOrWhiteSpace(request.BaseCurrency) || request.BaseCurrency.Length != 3 || request.Market.Length > 500000 || request.Forecasts.Length > 500000)
                {
                    throw new ArgumentException("Confirm tradable, consistently adjusted prices converted into a three-letter base currency");
                }

                return Results.Ok(ResearchPortfolioBacktester.Run(request.Market, request.Forecasts, request.Settings));
            }).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/archive/snapshots", async (DocumentSnapshot snapshot, ResearchArchive archive, CancellationToken cancellationToken) =>
            {
                await archive.SaveAsync(snapshot, cancellationToken);
                return Results.Ok(new
                {
                    snapshot.Id
                });
            }).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/archive/gdelt/daily", async (ArchiveImportRequest request, HistoricalDocumentAdapters adapter, CancellationToken cancellationToken) => Results.Ok(await adapter.ImportGdeltDailyAsync(request, cancellationToken))).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/archive/commoncrawl/lookup", async (CrawlLookupRequest request, HistoricalDocumentAdapters adapter, CancellationToken cancellationToken) => Results.Ok(await adapter.FindCommonCrawlCapturesAsync(request, cancellationToken))).AddEndpointFilter(HistoricalWriteAuth);
            app.MapGet("/api/archive/documents", async (DateTimeOffset? asOf, int? limit, HistoricalDocumentAdapters adapter, CancellationToken cancellationToken) => Results.Ok(await adapter.ReadDocumentsAsync(asOf ?? DateTimeOffset.UtcNow, limit ?? 500, cancellationToken))).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/archive/commoncrawl/extract", async (CrawlExtractRequest request, CommonCrawlWarcReader reader, CancellationToken cancellationToken) => Results.Ok(await reader.ImportAsync(request, cancellationToken))).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/discovery/train-validate", async (DiscoveryTrainRequest request, DiscoveryOrchestrator runner, CancellationToken cancellationToken) => Results.Ok(await runner.RunAsync(request, cancellationToken))).AddEndpointFilter(HistoricalWriteAuth);
            app.MapGet("/api/discovery/reports/{id}", async (string id, DiscoveryOrchestrator runner, CancellationToken cancellationToken) =>
            {
                var json = await runner.GetReportAsync(id, cancellationToken);
                return json is null ? Results.NotFound() : Results.Content(json, "application/json");
            }).AddEndpointFilter(HistoricalWriteAuth);
            // AI/ML training is explicitly operator-controlled: no automatic model promotion or live trading.
            app.MapPost("/api/ai/training-rows", async (EventFeatureRow[] rows, PredictionSqliteStore store, CancellationToken cancellationToken) => Results.Ok(new { upserted = await store.UpsertRowsAsync(rows, cancellationToken) })).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/ai/models/train", async (TrainEventModelRequest request, PredictionSqliteStore store, CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.Category) || request.Category.Length > 100 || request.Cutoff > DateTimeOffset.UtcNow)
                {
                    return Results.BadRequest("Invalid category or future cutoff");
                }

                try
                {
                    var rows = await store.GetMatureRowsAsync(request.Category, request.Cutoff, cancellationToken);
                    var model = EventProbabilityTrainer.Train(request.Category, rows, request.Cutoff, request.Options);
                    await store.SaveModelAsync(model, cancellationToken);
                    return Results.Ok(model);
                }
                catch (ArgumentException ex)
                {
                    return Results.BadRequest(ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    return Results.Problem(ex.Message, statusCode: 422);
                }
            }).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/ai/models/predict", async (PredictEventRequest request, PredictionSqliteStore store, CancellationToken cancellationToken) =>
            {
                var model = await store.GetModelAsync(request.ModelId, cancellationToken);
                if (model is null)
                {
                    return Results.NotFound();
                }

                try
                {
                    var forecast = EventProbabilityTrainer.Forecast(model, request.AsOf, request.Features);
                    await store.SaveForecastAsync(forecast, cancellationToken);
                    return Results.Ok(forecast);
                }
                catch (ArgumentException ex)
                {
                    return Results.BadRequest(ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    return Results.Problem(ex.Message, statusCode: 422);
                }
            }).AddEndpointFilter(HistoricalWriteAuth);
            app.MapGet("/api/ai/models/{id}", async (string id, PredictionSqliteStore store, CancellationToken cancellationToken) => await store.GetModelAsync(id, cancellationToken) is { } model ? Results.Ok(model) : Results.NotFound()).AddEndpointFilter(HistoricalWriteAuth);
            // Manual synchronization requires the same admin token as other write endpoints.
            app.MapPost("/api/data/sync", async (ExternalDataHub hub, CancellationToken cancellationToken) => Results.Ok(await hub.SynchronizeAsync(dataHubConnection, cancellationToken))).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/data/market/bootstrap", async (ExternalDataHub hub, CancellationToken cancellationToken) =>
                Results.Ok(await hub.BootstrapMarketHistoryAsync(cancellationToken))).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/predictions/event-impact", async (PredictionRequest req, HistoricalSqliteStore store, CancellationToken cancellationToken) =>
            {
                try
                {
                    return Results.Ok(await HistoricalPredictionEngine.PredictAsync(store, req, cancellationToken));
                }
                catch (InvalidOperationException ex)
                {
                    return Results.Problem(ex.Message, statusCode: 422);
                }
                catch (ArgumentException ex)
                {
                    return Results.BadRequest(ex.Message);
                }
            });
            app.MapGet("/api/data/news", async (int? limit, CancellationToken cancellationToken) =>
            {
                var results = new List<NewsCandidate>();
                await using var db = new Microsoft.Data.Sqlite.SqliteConnection(dataHubConnection);
                await db.OpenAsync(cancellationToken);
                await using var cmd = db.CreateCommand();
                cmd.CommandText = "SELECT id,title,url,source,published_utc,first_seen_utc,search_query FROM external_news_candidates ORDER BY first_seen_utc DESC LIMIT $n";
                cmd.Parameters.AddWithValue("$n", Math.Clamp(limit ?? 30, 1, 200));
                await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await r.ReadAsync(cancellationToken))
                {
                    results.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6)));
                }

                return Results.Ok(results);
            });
            // Every API route requires the operator token. Health probes remain available
            // for orchestrators and load balancers without exposing application data or compute.
            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments("/api") &&
                    !ApiRequestAuthorization.IsAuthorized(
                        Environment.GetEnvironmentVariable("ALGOTRADER_ADMIN_TOKEN"),
                        context.Request.Headers["X-Admin-Token"].ToString()))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.Response.Headers.WWWAuthenticate = "ApiKey";
                    return;
                }

                await next();
            });
            app.UseExceptionHandler(handler => handler.Run(async context =>
            {
                var ex = context.Features.Get<IExceptionHandlerFeature>()?.Error;
                var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("UnhandledException");
                logger.LogError(ex, "Unhandled request error {TraceId}", context.TraceIdentifier);
                context.Response.StatusCode = 500;
                await Results.Problem(title: "Unexpected server error", detail: "See server logs with trace identifier", statusCode: 500, extensions: new Dictionary<string, object?> { ["traceId"] = context.TraceIdentifier }).ExecuteAsync(context);
            }));
            static async ValueTask<object?> HistoricalWriteAuth(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
            {
                var configured = Environment.GetEnvironmentVariable("ALGOTRADER_ADMIN_TOKEN");
                var received = ctx.HttpContext.Request.Headers["X-Admin-Token"].ToString();
                if (!ApiRequestAuthorization.IsAuthorized(configured, received))
                {
                    return Results.Unauthorized();
                }

                return await next(ctx);
            }

            // Historical event intelligence endpoints: no paid APIs; caller supplies verified point-in-time data.
            app.MapPost("/api/historical/events", async (HistoricalEvent e, HistoricalSqliteStore store, CancellationToken cancellationToken) =>
            {
                await store.UpsertEventAsync(e, cancellationToken);
                return Results.Ok(new
                {
                    e.Id
                });
            }).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/historical/bars", async (HistoricalBar[] bars, HistoricalSqliteStore store, CancellationToken cancellationToken) =>
            {
                if (bars.Length > 100000)
                {
                    return Results.BadRequest("Max 100000 bars");
                }

                await store.UpsertBarsAsync(bars, cancellationToken);
                return Results.Ok(new
                {
                    count = bars.Length
                });
            }).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/historical/contexts", async (HistoricalContext c, HistoricalSqliteStore store, CancellationToken cancellationToken) =>
            {
                await store.UpsertContextAsync(c, cancellationToken);
                return Results.Ok(new
                {
                    c.EventId
                });
            }).AddEndpointFilter(HistoricalWriteAuth);
            app.MapGet("/api/historical/events", async (HistoricalSqliteStore store, CancellationToken cancellationToken) => Results.Ok(await store.EventsAsync(DateTimeOffset.UtcNow, cancellationToken)));
            app.MapPost("/api/historical/impacts", (ImpactRequest x) => Results.Ok(HistoricalAnalytics.CalculateImpacts(x.Event, x.AssetBars, x.BenchmarkBars, x.Horizons, x.Alpha, x.Beta)));
            app.MapPost("/api/historical/forecast", async (ForecastRequest x, HistoricalSqliteStore store, CancellationToken cancellationToken) =>
            {
                var candidates = await store.AnalogsAsync(x.AsOf, x.Category, cancellationToken);
                var matches = HistoricalAnalytics.FindAnalogs(x.Target, candidates, x.AsOf, x.MaxAnalogs);
                return Results.Ok(HistoricalAnalytics.Forecast(x.Symbol, x.HorizonBars, matches, x.HistoricalImpacts));
            });
            // Multi-strategy registry and deterministic portfolio coordination (no broker execution).
            var strategyRegistry = StrategyRegistry.BuiltIn();
            var portfolioCoordinator = new PortfolioCoordinator(strategyRegistry);
            // Only explicitly hash-approved local assemblies may be loaded. Disabled by default.
            var pluginHashes = builder.Configuration.GetSection("StrategyPlugins:ApprovedSha256").Get<Dictionary<string, string>>() ?? new();
            TrustedStrategyPluginLoader.Load(strategyRegistry, Path.GetFullPath("plugins"), pluginHashes);
            app.MapGet("/api/strategy-configurations", async (CancellationToken cancellationToken) => Results.Ok(await configStore.ListAsync(cancellationToken)));
            app.MapGet("/api/strategy-configurations/{id}", async (string id, CancellationToken cancellationToken) => await configStore.LoadAsync(id, cancellationToken) is { } saved ? Results.Ok(saved) : Results.NotFound()).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPut("/api/strategy-configurations/{id}", async (string id, StrategyEngineSettings body, CancellationToken cancellationToken) =>
            {
                foreach (var allocation in body.Allocations)
                {
                    strategyRegistry.Create(allocation.StrategyId);
                }

                await configStore.SaveAsync(id, body, cancellationToken);
                return Results.Ok(new
                {
                    id
                });
            }).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/strategy-state/{portfolio}/{symbol}", async (string portfolio, string symbol, EventRiskUpdate update, CancellationToken cancellationToken) =>
            {
                var machine = new EventDrivenStateMachine();
                var previous = await stateStore.LoadAsync(portfolio, symbol, cancellationToken);
                var next = machine.Advance(symbol, previous, update.RiskProbability, update.AsOf);
                await stateStore.SaveAsync(portfolio, next, cancellationToken);
                return Results.Ok(next);
            }).AddEndpointFilter(HistoricalWriteAuth);
            app.MapGet("/api/strategy-state/{portfolio}/{symbol}", async (string portfolio, string symbol, CancellationToken cancellationToken) => await stateStore.LoadAsync(portfolio, symbol, cancellationToken) is { } state ? Results.Ok(state) : Results.NotFound()).AddEndpointFilter(HistoricalWriteAuth);
            app.MapGet("/api/strategies", () => Results.Ok(strategyRegistry.List()));
            app.MapPost("/api/strategies/evaluate", (StrategyEvaluationRequest x) => Results.Ok(portfolioCoordinator.Evaluate(x.Snapshot, x.Settings)));
            app.MapPost("/api/strategies/backtest", (MultiStrategyBacktestRequest x) => Results.Ok(MultiAssetBacktester.Run(x.Market, portfolioCoordinator, x.StrategySettings, x.BacktestSettings, x.EventRiskByDate)));
            app.MapGet("/api/version", () =>
            {
                var assembly = Assembly.GetEntryAssembly() ?? typeof(Program).Assembly;
                var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                    ?? assembly.GetName().Version?.ToString()
                    ?? "unknown";
                return Results.Ok(new
                {
                    version,
                    commit = Environment.GetEnvironmentVariable("GIT_COMMIT"),
                    framework = RuntimeInformation.FrameworkDescription
                });
            });
            app.MapGet("/api/telemetry/research", () => Results.Ok(ResearchPipelineTelemetry.GetSnapshot()));
            app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }));
            app.MapHealthChecks("/health/ready", new HealthCheckOptions
            {
                ResponseWriter = async (context, report) =>
                {
                    context.Response.ContentType = "application/json";
                    var response = new
                    {
                        status = report.Status.ToString(),
                        checks = report.Entries.ToDictionary(
                            entry => entry.Key,
                            entry => new
                            {
                                status = entry.Value.Status.ToString(),
                                description = entry.Value.Description,
                                data = entry.Value.Data
                            })
                    };
                    await JsonSerializer.SerializeAsync(context.Response.Body, response, cancellationToken: context.RequestAborted);
                }
            });
            app.MapGet("/health", () => Results.Ok(new { status = "alive", readiness = "/health/ready" }));
            app.MapPost("/api/market/bars/bulk", async (MarketBarInput[] bars, AdoMarketBarRepository repo, CancellationToken cancellationToken) => Results.Ok(new { inserted = await repo.UpsertAsync(bars, cancellationToken) })).AddEndpointFilter(HistoricalWriteAuth);
            app.MapGet("/api/market/bars/{symbol}", async (string symbol, DateTimeOffset from, DateTimeOffset to, int? limit, AdoMarketBarRepository repo, CancellationToken cancellationToken) => Results.Ok(await repo.ReadAsync(symbol, from, to, limit ?? 1000, cancellationToken)));
            app.MapGet("/api/orders/recent", async (int? limit, EfTradingRepository repo, CancellationToken cancellationToken) => Results.Ok(await repo.RecentOrdersAsync(limit ?? 50, cancellationToken))).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/orders/intent", async (OrderEntity order, EfTradingRepository repo, CancellationToken cancellationToken) => Results.Ok(new { created = await repo.InsertOrderIntentAsync(order, System.Text.Json.JsonSerializer.Serialize(order), cancellationToken) })).AddEndpointFilter(HistoricalWriteAuth);
            app.MapPost("/api/quant/risk", (RiskRequest x) => Results.Ok(RiskAnalytics.Evaluate(x.DailyReturns, x.Confidence, x.AnnualRiskFreeRate)));
            app.MapPost("/api/quant/factors", (FactorRequest x) => Results.Ok(FactorModel.Fit(x.AssetReturns, x.Factors, x.Ridge)));
            app.MapPost("/api/quant/scenarios", (ScenarioRequest x) => Results.Ok(ScenarioAnalytics.Evaluate(x.Probabilities, x.AssetReturns, x.Weights)));
            app.MapPost("/api/quant/garch", (GarchRequest x) => Results.Ok(Garch11.Forecast(x.Residuals, x.Omega, x.Alpha, x.Beta, x.LastVariance)));
            app.MapPost("/api/quant/walk-forward", (WalkForwardRequest x) => Results.Ok(WalkForward.Generate(x.Samples, x.Train, x.Test, x.Embargo)));
            // Pure numerical endpoints: no external API or brokerage connection.
            app.MapPost("/api/quant/black-scholes", (OptionRequest x) => Results.Ok(BlackScholes.Evaluate(x.IsCall, x.Spot, x.Strike, x.Years, x.Rate, x.Volatility, x.DividendYield)));
            app.MapPost("/api/quant/implied-volatility", (ImpliedVolRequest x) => Results.Ok(new { volatility = BlackScholes.ImpliedVolatility(x.IsCall, x.MarketPrice, x.Spot, x.Strike, x.Years, x.Rate, x.DividendYield) }));
            app.MapPost("/api/quant/capm", (CapmRequest x) => Results.Ok(Capm.Fit(x.AssetReturns, x.MarketReturns, x.AnnualRiskFreeRate)));
            app.MapPost("/api/quant/markowitz", (MarkowitzRequest x) =>
            {
                var n = x.ExpectedReturns.Length;
                if (x.Covariance.Length != n || x.Covariance.Any(row => row.Length != n))
                {
                    return Results.BadRequest("Covariance must be NxN");
                }

                var matrix = new double[n, n];
                for (int i = 0; i < n; i++)
                {
                    for (int j = 0; j < n; j++)
                    {
                        matrix[i, j] = x.Covariance[i][j];
                    }
                }

                return Results.Ok(Markowitz.Optimize(x.ExpectedReturns, matrix, x.RiskAversion));
            });
            app.MapPost("/api/quant/event-study", (EventStudyRequest x) => Results.Ok(EventStudy.Evaluate(x.AssetReturns, x.BenchmarkReturns, x.Alpha, x.Beta)));
            app.MapPost("/api/backtest", (BacktestRequest x) =>
            {
                IBarStrategy strategy = x.Strategy.ToLowerInvariant() switch
                {
                    "momentum" => new MomentumStrategy(x.Fast),
                    "sma" => new MovingAverageCross(x.Fast, x.Slow),
                    _ => throw new ArgumentException("strategy must be momentum or sma")
                };
                return Results.Ok(Backtester.Run(x.Bars, strategy, new BacktestSettings(x.InitialCapital, x.CommissionBps, x.SlippageBps), new RiskLimits(x.MaxPositionFraction, x.MaxDrawdownStop)));
            });
            // Agent is disabled unless research is explicitly enabled; no unauthenticated paid trigger.
            app.MapPost("/api/research/run", async (HttpContext context, AutonomousResearchAgent agent, CancellationToken cancellationToken) =>
            {
                if (!settings.Enabled)
                {
                    return Results.Problem("Research is disabled", statusCode: 403);
                }

                var admin = Environment.GetEnvironmentVariable("ALGOTRADER_ADMIN_TOKEN");
                if (string.IsNullOrWhiteSpace(admin) || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(context.Request.Headers["X-Admin-Token"].ToString().PadRight(128)[..128]), System.Text.Encoding.UTF8.GetBytes(admin.PadRight(128)[..128])))
                {
                    return Results.Unauthorized();
                }

                var topic = context.Request.Query["topic"].ToString();
                if (string.IsNullOrWhiteSpace(topic) || topic.Length > 180)
                {
                    return Results.BadRequest("topic required (max 180 chars)");
                }

                return Results.Ok(await agent.RunAsync(topic, new ResearchAgentPolicy(), cancellationToken));
            });
            app.MapGet("/api/config/limits", async (DocumentFilterOptions cfg, MonthlyDocumentQuota quota, DataHubOptions hub, CancellationToken cancellationToken) => Results.Ok(new { monthlyDocumentLimit = cfg.MaximumDocumentsPerMonth, usedThisMonth = await quota.GetUsedAsync(cancellationToken), maxAssets = hub.MaxAssets, assets = hub.Assets, minimumCharacters = cfg.MinimumCharacters, maximumCharacters = cfg.MaximumCharacters, minimumRelevantTerms = cfg.MinimumRelevantTerms })).AddEndpointFilter(HistoricalWriteAuth);
            app.MapGet("/api/budget", async (IBudgetGuard b, CancellationToken cancellationToken) => Results.Ok(await b.GetStatusAsync(cancellationToken)));
            app.MapGet("/api/signals", async (IRepository r, CancellationToken cancellationToken) => Results.Ok(await r.LatestSignalsAsync(30, cancellationToken)));
            app.MapGet("/api/documents", async (IRepository r, CancellationToken cancellationToken) => Results.Ok((await r.LatestDocumentsAsync(30, cancellationToken)).Select(d => new { d.Id, d.Title, d.Url, d.Mission, d.FirstSeenAt, d.Sha256 })));
            app.MapGet("/", () => Results.Content("""<!doctype html><html><head><meta charset="utf-8"><title>AlgoTrader Intelligence</title><style>body{font:16px system-ui;max-width:950px;margin:3em auto;padding:1em;background:#111827;color:#f9fafb}a{color:#93c5fd}pre{white-space:pre-wrap;background:#1f2937;padding:1em;border-radius:8px}button{padding:.7em}</style></head><body><h1>AlgoTrader Intelligence</h1><p>Research monitor (read-only)</p><button onclick="refresh()">Refresh</button><h2>Budget (USD)</h2><pre id="budget"></pre><h2>Signals</h2><pre id="signals"></pre><h2>Documents</h2><pre id="documents"></pre><script>async function refresh(){for(const k of ['budget','signals','documents']){try{const r=await fetch('/api/'+k);document.getElementById(k).textContent=JSON.stringify(await r.json(),null,2)}catch(e){document.getElementById(k).textContent=String(e)}}}refresh()</script></body></html>""", "text/html"));
            app.Run();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }
}
