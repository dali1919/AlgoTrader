using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AlgoTrader.Application;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Prediction;
using AlgoTrader.Quant;
using AlgoTrader.Trading;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;

namespace AlgoTrader.Host;

internal static class HostServiceRegistration
{
    public static async Task RegisterAsync(WebApplicationBuilder builder)
    {
        LoadConfiguration(builder);
        builder.Services.AddSingleton(serviceProvider =>
        {
            var registrations = serviceProvider.GetRequiredService<IServiceProviderIsService>();
            var available = new List<string>();
            if (registrations.IsService(typeof(AlgoTrader.Macro.IMacroAgent)))
            {
                available.Add("Macro");
            }
            if (registrations.IsService(typeof(AlgoTrader.Equity.IEquityAgent)))
            {
                available.Add("Equity");
            }
            if (registrations.IsService(typeof(AlgoTrader.News.INewsAgent)))
            {
                available.Add("News");
            }
            if (registrations.IsService(typeof(AlgoTrader.Risk.IRiskAgent)))
            {
                available.Add("Risk");
            }
            return new AgentModuleCatalog(builder.Configuration, available);
        });

        var settings = GetResearchSettings(builder);
        var industrialConnection = CreateIndustrialConnection(settings.DatabasePath);

        await RegisterPlatformServicesAsync(builder, settings, industrialConnection);
        RegisterResearchServices(builder, settings, industrialConnection);
        builder.Services.AddMacroEquityAnalysis(builder.Configuration);
        RegisterDataHubServices(builder, industrialConnection);
        builder.Services.AddNewsRiskAgents(industrialConnection, builder.Configuration);
        await RegisterFeatureStoresAsync(builder, settings, industrialConnection);
        RegisterStrategyServices(builder);
    }

    private static void LoadConfiguration(WebApplicationBuilder builder)
    {
        builder.Configuration.AddEnvironmentVariables();
    }

    private static ResearchOptions GetResearchSettings(WebApplicationBuilder builder)
    {
        builder.Services.Configure<ResearchOptions>(
            builder.Configuration.GetSection("Research"));

        var settings = builder.Configuration
            .GetSection("Research")
            .Get<ResearchOptions>() ?? new ResearchOptions();

        builder.Services.AddSingleton(settings);
        return settings;
    }

    private static string CreateIndustrialConnection(string databasePath)
    {
        var databaseDirectory = Path.GetDirectoryName(Path.GetFullPath(databasePath))
            ?? throw new InvalidOperationException("The database path must include a directory.");

        Directory.CreateDirectory(databaseDirectory);

        var industrialPath = Path.Combine(databaseDirectory, "algtrader-industrial.db");
        return $"Data Source={industrialPath};Cache=Shared;Default Timeout=30";
    }

    private static async Task RegisterPlatformServicesAsync(
        WebApplicationBuilder builder,
        ResearchOptions settings,
        string industrialConnection)
    {
        builder.Services.AddDbContextFactory<TradingDbContext>(
            options => options.UseSqlite(industrialConnection));
        builder.Services.AddSingleton<EfTradingRepository>();
        builder.Services.AddSingleton(serviceProvider =>
            new AdoMarketBarRepository(
                industrialConnection,
                serviceProvider.GetRequiredService<ILogger<AdoMarketBarRepository>>()));
        builder.Services.AddHostedService<OutboxDispatcher>();

        builder.Services.AddHealthChecks()
            .AddCheck<TradingDbHealthCheck>("trading-database")
            .AddCheck<BudgetHealthCheck>("budget");

        RegisterApiServices(builder);

        var database = new SqliteStore(settings.DatabasePath)
        {
            MonthlyLimitUsd = settings.MonthlyBudgetUsd,
            DailyLimitUsd = settings.DailyBudgetUsd
        };

        await database.InitializeAsync(CancellationToken.None);

        builder.Services.AddSingleton(database);
        builder.Services.AddSingleton<IRepository>(database);
        builder.Services.AddSingleton<IBudgetGuard>(database);
    }

    private static void RegisterApiServices(WebApplicationBuilder builder)
    {
        builder.Services.AddControllers();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc(
                "v1",
                new OpenApiInfo
                {
                    Title = "AlgoTrader API",
                    Version = "v1"
                });

            options.AddSecurityDefinition(
                "AdminToken",
                new OpenApiSecurityScheme
                {
                    Description = "Admin API key. Enter the value of ALGOTRADER_ADMIN_TOKEN without a Bearer prefix.",
                    Name = "X-Admin-Token",
                    In = ParameterLocation.Header,
                    Type = SecuritySchemeType.ApiKey
                });

            options.AddSecurityRequirement(document =>
                new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("AdminToken", document)] = []
                });
        });
    }

    private static void RegisterResearchServices(
        WebApplicationBuilder builder,
        ResearchOptions settings,
        string industrialConnection)
    {
        builder.Services.AddHttpClient("external", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AlgoTrader-Research/0.1");
        }).ConfigurePrimaryHttpMessageHandler(
            () => new HttpClientHandler { AllowAutoRedirect = false });

        builder.Services.AddSingleton<IWebSearch>(serviceProvider =>
        {
            var httpClient = serviceProvider
                .GetRequiredService<IHttpClientFactory>()
                .CreateClient("external");

            return settings.SearchProvider.Equals(
                "brave",
                StringComparison.OrdinalIgnoreCase)
                    ? new BraveSearch(
                        httpClient,
                        builder.Configuration["BRAVE_API_KEY"] ?? string.Empty)
                    : new RssSearch(httpClient);
        });

        builder.Services.AddSingleton<SafePageFetcher>(serviceProvider =>
        {
            var httpClient = serviceProvider
                .GetRequiredService<IHttpClientFactory>()
                .CreateClient("external");

            return new SafePageFetcher(httpClient);
        });
        builder.Services.AddSingleton<IWebDocumentFetcher>(
            serviceProvider => serviceProvider.GetRequiredService<SafePageFetcher>());

        builder.Services.AddSingleton<IAiExtractor>(serviceProvider =>
        {
            var httpClient = serviceProvider
                .GetRequiredService<IHttpClientFactory>()
                .CreateClient("external");

            var apiKey = builder.Configuration["OPENAI_API_KEY"] ?? string.Empty;

            return new OpenAiExtractor(
                httpClient,
                apiKey,
                settings.OpenAiModel,
                settings.InputCostPerMillionUsd,
                settings.OutputCostPerMillionUsd);
        });

        var filterOptions = builder.Configuration
            .GetSection("DocumentFilter")
            .Get<DocumentFilterOptions>() ?? new DocumentFilterOptions();

        builder.Services.AddSingleton(filterOptions);
        builder.Services.AddSingleton<DocumentPreFilter>();

        var contentOptions = builder.Configuration.GetSection("DocumentContent").Get<DocumentTextStorageOptions>() ?? new();
        contentOptions.Validate();
        builder.Services.AddSingleton(contentOptions);
        builder.Services.AddSingleton(contentOptions.Storage);
        builder.Services.AddSingleton<IDocumentContentReader>(new VerifiedDocumentContentReader(industrialConnection, contentOptions.Storage));
        builder.Services.AddSingleton<IAgentContractStore>(new SqliteAgentContractStore(industrialConnection));
        builder.Services.AddSingleton<IDocumentManifestReader>(new SqliteDocumentManifestReader(industrialConnection));
        builder.Services.AddSingleton<IMacroVintageReader>(new SqliteMacroSourceStore(industrialConnection));
        builder.Services.AddSingleton<IMarketObservationReader>(new SqliteMarketObservationReader(industrialConnection));
        builder.Services.AddSingleton<INewsEventReader>(new SqliteNewsSourceStore(industrialConnection));
        builder.Services.AddSingleton<INewsArticleReader>(new SqliteNewsArticleReader(industrialConnection));
        builder.Services.AddSingleton<ICorporateReportReader>(new SqliteCorporateReportStore(industrialConnection));
        builder.Services.AddSingleton<IInputSnapshotStore>(new SqliteInputSnapshotStore(industrialConnection));
        builder.Services.AddSingleton<INativeSourceVersionReader>(new SqliteNativeSourceVersionReader(industrialConnection));
        var secOptions = builder.Configuration.GetSection("SecSources").Get<SecSourceOptions>() ?? new();
        builder.Services.AddHttpClient("sec-sources", client => client.Timeout = TimeSpan.FromMinutes(2))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.AddSingleton(serviceProvider => new SecCorporateReportImporter(
            serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("sec-sources"), industrialConnection, secOptions, serviceProvider.GetRequiredService<DocumentTextStorageOptions>()));
        var databaseConnection = $"Data Source={settings.DatabasePath}";
        builder.Services.AddSingleton(
            new MonthlyDocumentQuota(databaseConnection, filterOptions));
        builder.Services.AddSingleton<IMonthlyDocumentQuota>(
            serviceProvider => serviceProvider.GetRequiredService<MonthlyDocumentQuota>());
        builder.Services.AddSingleton<IExtractionCache>(
            new SqliteExtractionCache(databaseConnection));
        builder.Services.AddSingleton<DocumentAnalysisService>();

        builder.Services.AddSingleton(new ResearchArchive(industrialConnection, contentOptions.Storage));
        builder.Services.AddSingleton(new MacroVintageStore(industrialConnection));
        builder.Services.AddSingleton<IAnalyzedDocumentSink, AnalyzedDocumentSink>();
        builder.Services.AddSingleton<ResearchPipeline>();
        builder.Services.AddSingleton<AutonomousResearchAgent>();
        builder.Services.AddHostedService<ResearchWorker>();
    }

    private static void RegisterDataHubServices(
        WebApplicationBuilder builder,
        string industrialConnection)
    {
        var dataHubOptions = builder.Configuration
            .GetSection("DataHub")
            .Get<DataHubOptions>() ?? new DataHubOptions();

        dataHubOptions.ApplyDefaults();
        builder.Services.AddSingleton(dataHubOptions);

        builder.Services.AddHttpClient("data-hub", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(45);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "AlgoTrader-DataHub/1.0 (research)");
        }).AddHttpMessageHandler(() => new SafeGetRetryHandler());

        builder.Logging.AddFilter(
            "System.Net.Http.HttpClient.data-hub",
            LogLevel.Warning);

        builder.Services.AddHttpClient("market-data", client =>
        {
            client.Timeout = TimeSpan.FromMinutes(3);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "AlgoTrader-MarketData/1.0 (research)");
        });

        RegisterHistoricalMarketDataProviders(builder);
        RegisterDataHubProviders(builder, dataHubOptions, industrialConnection);
    }

    private static void RegisterHistoricalMarketDataProviders(
        WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<IMarketHistoryProvider>(serviceProvider =>
        {
            var httpClient = serviceProvider
                .GetRequiredService<IHttpClientFactory>()
                .CreateClient("market-data");

            return new TwelveDataMarketHistoryProvider(
                httpClient,
                builder.Configuration["TWELVEDATA_API_KEY"] ?? string.Empty,
                serviceProvider.GetRequiredService<ILogger<TwelveDataMarketHistoryProvider>>());
        });

        builder.Services.AddSingleton<IMarketHistoryProvider>(serviceProvider =>
        {
            var httpClient = serviceProvider
                .GetRequiredService<IHttpClientFactory>()
                .CreateClient("market-data");

            return new AlpacaMarketHistoryProvider(
                httpClient,
                builder.Configuration["ALPACA_API_KEY_ID"] ?? string.Empty,
                builder.Configuration["ALPACA_API_SECRET_KEY"] ?? string.Empty,
                serviceProvider.GetRequiredService<ILogger<AlpacaMarketHistoryProvider>>());
        });
    }

    private static void RegisterDataHubProviders(
        WebApplicationBuilder builder,
        DataHubOptions dataHubOptions,
        string industrialConnection)
    {
        var marketDataAssets = dataHubOptions.Assets
            .Select(asset => asset.ToMarketDataAsset())
            .ToArray();

        builder.Services.AddSingleton<IReadOnlyList<MarketDataAsset>>(marketDataAssets);
        builder.Services.AddSingleton(InstrumentCatalogFactory.Create(marketDataAssets, dataHubOptions.InitialHistoryStart));
        builder.Services.AddSingleton<IInstrumentCatalogStore>(new SqliteInstrumentCatalogStore(industrialConnection));
        builder.Services.AddSingleton<ITradingCalendarStore>(new SqliteTradingCalendarStore(industrialConnection));
        builder.Services.AddSingleton(serviceProvider =>
            new MarketHistorySynchronizer(
                serviceProvider.GetRequiredService<AdoMarketBarRepository>(),
                serviceProvider.GetRequiredService<IHistoricalStore>(),
                marketDataAssets,
                serviceProvider.GetServices<IMarketHistoryProvider>(),
                dataHubOptions.InitialHistoryStart,
                serviceProvider.GetRequiredService<ILogger<MarketHistorySynchronizer>>(),
                serviceProvider.GetRequiredService<InstrumentCatalogSnapshot>()));

        builder.Services.AddSingleton<IMarketDataProvider>(serviceProvider =>
            new AlphaVantageMarketDataProvider(
                serviceProvider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("data-hub"),
                builder.Configuration["ALPHAVANTAGE_API_KEY"] ?? string.Empty));

        builder.Services.AddSingleton<IMacroDataProvider>(serviceProvider =>
            new FredAlfredMacroDataProvider(
                serviceProvider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("data-hub"),
                builder.Configuration["FRED_API_KEY"] ?? string.Empty));

        builder.Services.AddSingleton(serviceProvider =>
            new FedRssDocumentSynchronizer(
                serviceProvider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("data-hub"),
                serviceProvider.GetRequiredService<IWebDocumentFetcher>(),
                industrialConnection,
                dataHubOptions,
                serviceProvider.GetRequiredService<ILogger<FedRssDocumentSynchronizer>>(),
                serviceProvider.GetRequiredService<DocumentTextStorageOptions>()));

        builder.Services.AddSingleton<IFedRssDocumentSynchronizer>(serviceProvider =>
            serviceProvider.GetRequiredService<FedRssDocumentSynchronizer>());

        builder.Services.AddSingleton(serviceProvider =>
            new ExternalDataHub(
                serviceProvider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("data-hub"),
                dataHubOptions,
                serviceProvider.GetServices<IMacroDataProvider>(),
                serviceProvider.GetRequiredService<MarketHistorySynchronizer>(),
                serviceProvider.GetRequiredService<IFedRssDocumentSynchronizer>(),
                serviceProvider.GetRequiredService<ILogger<ExternalDataHub>>()));

        builder.Services.AddHostedService<DataHubWorker>();

        builder.Services.AddSingleton(serviceProvider =>
            new HistoricalDocumentAdapters(
                serviceProvider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("data-hub"),
                industrialConnection,
                serviceProvider.GetRequiredService<ILogger<HistoricalDocumentAdapters>>(),
                serviceProvider.GetRequiredService<DocumentTextStorageOptions>()));

        builder.Services.AddSingleton(serviceProvider =>
            new CommonCrawlWarcReader(
                serviceProvider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("data-hub"),
                industrialConnection,
                serviceProvider.GetRequiredService<ILogger<CommonCrawlWarcReader>>(),
                serviceProvider.GetRequiredService<DocumentTextStorageOptions>()));

        builder.Services.AddSingleton<IDocumentIngestionStore>(new SqliteDocumentIngestionStore(industrialConnection));
        builder.Services.AddSingleton<IDocumentProvenanceStore>(serviceProvider => new SqliteDocumentProvenanceStore(industrialConnection, serviceProvider.GetRequiredService<ContentStorageOptions>()));
        builder.Services.AddSingleton(serviceProvider => new DocumentIngestionReplayService(industrialConnection,
            serviceProvider.GetRequiredService<HistoricalDocumentAdapters>(), serviceProvider.GetRequiredService<CommonCrawlWarcReader>()));

        builder.Services.AddSingleton(serviceProvider =>
            new DiscoveryOrchestrator(
                serviceProvider.GetRequiredService<ResearchArchive>(),
                industrialConnection,
                serviceProvider.GetRequiredService<DataHubOptions>(),
                serviceProvider.GetRequiredService<AdoMarketBarRepository>(),
                serviceProvider.GetRequiredService<IReadOnlyList<MarketDataAsset>>(),
                serviceProvider.GetRequiredService<InstrumentCatalogSnapshot>(),
                serviceProvider.GetRequiredService<ITradingCalendarStore>()));
    }

    private static async Task RegisterFeatureStoresAsync(
        WebApplicationBuilder builder,
        ResearchOptions settings,
        string industrialConnection)
    {
        var databaseConnection = $"Data Source={settings.DatabasePath}";

        var historicalStore = CreateHistoricalStore(builder.Configuration, databaseConnection);
        await historicalStore.InitializeAsync();
        builder.Services.AddSingleton<IHistoricalStore>(historicalStore);

        builder.Configuration["DataHub:ConnectionString"] = industrialConnection;
        builder.Services.AddSingleton(new DataHubConnection(industrialConnection));
        builder.Services.AddSingleton(new NewsCandidateStore(industrialConnection));

        var strategyConfigurationStore = new StrategyConfigurationStore(databaseConnection);
        await strategyConfigurationStore.InitializeAsync();
        builder.Services.AddSingleton(strategyConfigurationStore);

        var positionStateStore = new PositionStateStore(databaseConnection);
        await positionStateStore.InitializeAsync();
        builder.Services.AddSingleton(positionStateStore);

        var predictionStore = new PredictionSqliteStore(industrialConnection);
        builder.Services.AddSingleton(predictionStore);
        builder.Services.AddSingleton<ITrainingDatasetStore>(new SqliteTrainingDatasetStore(industrialConnection));
        builder.Services.AddSingleton<IEventEvidenceStore>(new SqliteEventEvidenceStore(industrialConnection));
    }

    private static IHistoricalStore CreateHistoricalStore(
        IConfiguration configuration,
        string connectionString)
    {
        var provider = configuration["HistoricalStorage:Provider"] ?? "Sqlite";

        return provider.ToUpperInvariant() switch
        {
            "SQLITE" => new SqliteHistoricalStore(connectionString),
            _ => throw new InvalidOperationException(
                $"Historical storage provider '{provider}' is not registered.")
        };
    }

    private static void RegisterStrategyServices(WebApplicationBuilder builder)
    {
        var strategyRegistry = StrategyRegistry.BuiltIn();

        var approvedPluginHashes = builder.Configuration
            .GetSection("StrategyPlugins:ApprovedSha256")
            .Get<Dictionary<string, string>>() ?? new Dictionary<string, string>();

        TrustedStrategyPluginLoader.Load(
            strategyRegistry,
            Path.GetFullPath("plugins"),
            approvedPluginHashes);

        builder.Services.AddSingleton(strategyRegistry);
        builder.Services.AddSingleton(new PortfolioCoordinator(strategyRegistry));
        builder.Services.AddSingleton(new EventDrivenStateMachine());
    }
}
