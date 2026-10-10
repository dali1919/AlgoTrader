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
            builder.Services.AddSingleton(settings);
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
            builder.Services.AddControllers();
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
            builder.Services.AddSingleton(new DataHubConnection(dataHubConnection));
            builder.Services.AddSingleton(new NewsCandidateStore(dataHubConnection));
            var configStore = new StrategyConfigurationStore("Data Source=" + settings.DatabasePath);
            await configStore.InitializeAsync();
            builder.Services.AddSingleton(configStore);
            var stateStore = new PositionStateStore("Data Source=" + settings.DatabasePath);
            await stateStore.InitializeAsync();
            builder.Services.AddSingleton(stateStore);
            var predictionStore = new PredictionSqliteStore(industrialConnection);
            builder.Services.AddSingleton(predictionStore);
            var strategyRegistry = StrategyRegistry.BuiltIn();
            var pluginHashes = builder.Configuration.GetSection("StrategyPlugins:ApprovedSha256").Get<Dictionary<string, string>>() ?? new();
            TrustedStrategyPluginLoader.Load(strategyRegistry, Path.GetFullPath("plugins"), pluginHashes);
            builder.Services.AddSingleton(strategyRegistry);
            builder.Services.AddSingleton(new PortfolioCoordinator(strategyRegistry));
            builder.Services.AddSingleton(new EventDrivenStateMachine());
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

            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments("/api")
                    && !ApiRequestAuthorization.IsAuthorized(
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
                var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
                var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("UnhandledException");
                logger.LogError(exception, "Unhandled request error {TraceId}", context.TraceIdentifier);
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await Results.Problem(
                    title: "Unexpected server error",
                    detail: "See server logs with trace identifier",
                    statusCode: StatusCodes.Status500InternalServerError,
                    extensions: new Dictionary<string, object?> { ["traceId"] = context.TraceIdentifier })
                    .ExecuteAsync(context);
            }));
            app.MapControllers();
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
