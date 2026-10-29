using System;
using System.Reflection;
using AlgoTrader.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using AlgoTrader.Persistence;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
    public static Task RegisterAsync(WebApplicationBuilder builder)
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
            if (registrations.IsService(typeof(AlgoTrader.Aggregation.IAggregationService)))
            {
                available.Add("Aggregation");
            }
            return new AgentModuleCatalog(builder.Configuration, available);
        });

        var settings = GetResearchSettings(builder);
        var legacyConnection = CreateIndustrialConnection(settings.DatabasePath);
        var directory = Path.GetDirectoryName(Path.GetFullPath(settings.DatabasePath))!;
        var storageProvider = builder.Configuration["Persistence:Provider"] ?? "Sqlite";
        if (!storageProvider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase)
            && !builder.Services.Any(descriptor => descriptor.ServiceType == typeof(ISpecialistPersistenceProvider)))
        {
            throw new InvalidOperationException($"Persistence provider '{storageProvider}' is not registered.");
        }
        var databases = SpecialistDatabaseOptions.Create(directory);
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            databases.Paths[domain] = builder.Configuration[$"Persistence:{domain}:DatabasePath"] ?? databases.Paths[domain];
        }
        databases.Validate();
        var researchPath = SpecialistDatabaseOptions.CanonicalPath(settings.DatabasePath);
        if (databases.Paths.Values.Any(path => SpecialistDatabaseOptions.CanonicalPath(path) == researchPath))
        {
            throw new ArgumentException("Specialist databases must be separate from the shared budget/research database.");
        }
        builder.Services.AddSingleton(databases);
        builder.Services.TryAddSingleton<ISpecialistPersistenceProvider>(provider =>
            new SqliteSpecialistPersistenceProvider(provider.GetRequiredService<SpecialistDatabaseOptions>(), legacyConnection,
                provider.GetRequiredService<DocumentTextStorageOptions>(), provider.GetRequiredService<ILoggerFactory>()));
        RegisterSpecialistStores(builder);
        var industrialConnection = databases.Connection(PersistenceDomain.Risk);

        RegisterPlatformServices(builder, settings, legacyConnection);
        RegisterResearchServices(builder, settings, databases.Connection(PersistenceDomain.News));
        builder.Services.AddMacroEquityAnalysis(builder.Configuration);
        RegisterDataHubServices(builder, industrialConnection);
        builder.Services.AddNewsRiskAgents(industrialConnection, builder.Configuration);
        RegisterFeatureStores(builder, settings, legacyConnection);
        RegisterStrategyServices(builder);
        RegisterAggregation(builder, directory, legacyConnection, settings.DatabasePath, databases);
        RegisterNativeTechnical(builder, industrialConnection);
        return Task.CompletedTask;
    }

    private static void RegisterNativeTechnical(WebApplicationBuilder builder, string connectionString)
    {
        AlgoTrader.Technical.ML.TechnicalMlServices.AddTechnicalMachineLearning(builder.Services);
        builder.Services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        builder.Services.AddSingleton<NativeTechnicalInputReader>();
        builder.Services.AddSingleton<NativeTechnicalPipeline>();
        builder.Services.AddSingleton<AlgoTrader.MachineLearning.IMlResearchStore>(
            new AlgoTrader.Persistence.MachineLearning.Sqlite.SqliteMlResearchStore(connectionString, NativeTechnicalPipeline.EngineId));
        builder.Services.AddSingleton<AlgoTrader.MachineLearning.IMlInferenceStore>(
            new AlgoTrader.Persistence.MachineLearning.Sqlite.SqliteMlInferenceStore(connectionString, NativeTechnicalPipeline.EngineId));
    }

    private static void RegisterAggregation(WebApplicationBuilder builder, string directory, string legacyConnection,
        string researchPath, SpecialistDatabaseOptions databases)
    {
        var path = builder.Configuration["Persistence:Aggregation:DatabasePath"] ?? Path.Combine(directory, "aggregation.db");
        var canonical = SpecialistDatabaseOptions.CanonicalPath(path);
        var reserved = databases.Paths.Values.Append(researchPath)
            .Append(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(legacyConnection).DataSource);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        if (path == ":memory:" || reserved.Any(value => comparer.Equals(SpecialistDatabaseOptions.CanonicalPath(value), canonical)))
        {
            throw new ArgumentException("Aggregation requires a distinct durable database path.");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(canonical)!);
        var options = builder.Configuration.GetSection("Agents:Aggregation:Scoring").Get<AlgoTrader.Aggregation.AggregationOptions>()
            ?? new AlgoTrader.Aggregation.AggregationOptions();
        options.Validate();
        builder.Services.AddSingleton(options);
        builder.Services.TryAddSingleton<IAggregationStore>(new SqliteAggregationStore(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = canonical,
            ForeignKeys = true,
            Pooling = false
        }.ToString()));
        builder.Services.AddSingleton<AlgoTrader.Aggregation.IAggregationService, AlgoTrader.Aggregation.DeterministicAggregationService>();
        builder.Services.AddSingleton<AlgoTrader.Aggregation.VerifiedAggregationRunner>();
        var metaOptions = builder.Configuration.GetSection("Agents:Aggregation:ML").Get<AlgoTrader.Aggregation.MetaAggregationOptions>() ?? new();
        metaOptions = metaOptions with
        {
            Enabled = metaOptions.Enabled && builder.Configuration.GetValue<bool>("Agents:Aggregation:Enabled")
        };
        AlgoTrader.Aggregation.ML.MetaAggregationServiceCollectionExtensions.AddLightGbmMetaAggregation(builder.Services, metaOptions,
            target => new AlgoTrader.Persistence.MachineLearning.Sqlite.SqliteMlResearchStore(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = canonical, ForeignKeys = true, Pooling = false }.ToString(),
                AlgoTrader.Ensemble.ML.LightGbmMetaModel.Engine, target));
    }

    private static void RegisterSpecialistStores(WebApplicationBuilder builder)
    {
        var services = builder.Services;
        foreach (var domain in new[] { PersistenceDomain.News, PersistenceDomain.Equity, PersistenceDomain.Macro })
        {
            services.TryAddKeyedSingleton<IDocumentContentReader>(domain, (provider, key) =>
                (Equals(key, PersistenceDomain.News) ? provider.GetRequiredService<IDocumentCollectionStore>()
                    : provider.GetRequiredKeyedService<IDocumentCollectionStore>(key)).Content);
            services.TryAddKeyedSingleton<IDocumentManifestReader>(domain, (provider, key) =>
                (Equals(key, PersistenceDomain.News) ? provider.GetRequiredService<IDocumentCollectionStore>()
                    : provider.GetRequiredKeyedService<IDocumentCollectionStore>(key)).Manifests);
        }
        services.TryAddSingleton<IDocumentContentReader>(provider => new FederatedDocumentContentReader(
            [provider.GetRequiredKeyedService<IDocumentContentReader>(PersistenceDomain.News),
                provider.GetRequiredKeyedService<IDocumentContentReader>(PersistenceDomain.Equity),
                provider.GetRequiredKeyedService<IDocumentContentReader>(PersistenceDomain.Macro)]));
        services.TryAddSingleton<IDocumentManifestReader>(provider => new FederatedDocumentManifestReader(
            [provider.GetRequiredKeyedService<IDocumentManifestReader>(PersistenceDomain.News),
                provider.GetRequiredKeyedService<IDocumentManifestReader>(PersistenceDomain.Equity),
                provider.GetRequiredKeyedService<IDocumentManifestReader>(PersistenceDomain.Macro)]));
        services.TryAddSingleton<IAgentContractStore, SpecialistResultRouter>();
        services.TryAddSingleton<IAnalysisInputVerifier>(provider => new SelectedAnalysisInputVerifier(
            new Dictionary<string, IAnalysisInputVerifier>(StringComparer.Ordinal)
            {
                ["macro"] = provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IAnalysisInputVerifier>(PersistenceDomain.Macro),
                ["market"] = provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IAnalysisInputVerifier>(PersistenceDomain.Risk),
                ["news-event"] = provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IAnalysisInputVerifier>(PersistenceDomain.News),
                ["filing"] = provider.GetRequiredService<ISecReportPersistence>().InputVerifier
            },
            [new(provider.GetRequiredService<IDocumentCollectionStore>().Sources, provider.GetRequiredService<IDocumentCollectionStore>().InputVerifier),
                new(provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro).Sources, provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro).InputVerifier),
                new(provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Equity).Sources, provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Equity).InputVerifier)]));
        services.TryAddSingleton<IInputSnapshotStore, SpecialistSnapshotRouter>();
        services.TryAddSingleton<IDocumentCatalogReader>(provider => new FederatedDocumentCatalogReader(
            new Dictionary<string, IDocumentCatalogReader>(StringComparer.Ordinal)
            {
                ["news"] = provider.GetRequiredService<IDocumentCollectionStore>().Catalog,
                ["macro"] = provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro).Catalog,
                ["equity"] = provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Equity).Catalog
            }));
        services.TryAddSingleton<IDocumentReaderScopeResolver>(provider => new DocumentReaderScopeResolver(
            new Dictionary<string, IDocumentContentReader>(StringComparer.Ordinal)
            {
                ["news"] = provider.GetRequiredService<IDocumentCollectionStore>().Content,
                ["macro"] = provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro).Content,
                ["equity"] = provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Equity).Content
            },
            new Dictionary<string, IDocumentManifestReader>(StringComparer.Ordinal)
            {
                ["news"] = provider.GetRequiredService<IDocumentCollectionStore>().Manifests,
                ["macro"] = provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro).Manifests,
                ["equity"] = provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Equity).Manifests
            }));
        services.TryAddSingleton<IDocumentSourceReader>(provider => new FederatedDocumentSourceReader(
            [provider.GetRequiredService<IDocumentCollectionStore>().Sources,
                provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro).Sources,
                provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Equity).Sources]));
        services.TryAddSingleton<INativeSourceVersionReader, SpecialistSourceRouter>();
        services.TryAddSingleton(provider => provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IMacroVintageReader>(PersistenceDomain.Macro));
        services.TryAddSingleton<ICorporateReportReader>(provider => provider.GetRequiredService<ISecReportPersistence>());
        services.TryAddSingleton<ICorporateReportVersionReader>(provider => provider.GetRequiredService<ISecReportPersistence>());
        services.TryAddSingleton(provider => provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<INewsEventReader>(PersistenceDomain.News));
        services.TryAddSingleton(provider => provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IMarketObservationReader>(PersistenceDomain.Risk));
        services.TryAddSingleton<AlgoTrader.Persistence.Macro.MacroPersistence>();
        services.TryAddSingleton<AlgoTrader.Persistence.Equity.EquityPersistence>();
        services.TryAddSingleton<AlgoTrader.Macro.IMacroEvidenceReader>(provider => new NativeMacroEvidenceReader(provider.GetRequiredService<AlgoTrader.Persistence.Macro.MacroPersistence>().Sources));
        services.TryAddSingleton<AlgoTrader.Equity.IEquityEvidenceReader>(provider => new NativeEquityEvidenceReader(provider.GetRequiredService<AlgoTrader.Persistence.Equity.EquityPersistence>().Sources));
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

    private static void RegisterPlatformServices(
        WebApplicationBuilder builder,
        ResearchOptions settings,
        string industrialConnection)
    {
        builder.Services.AddDbContextFactory<TradingDbContext>(
            options => options.UseSqlite(industrialConnection));
        builder.Services.TryAddSingleton<ITradingPersistence, SqliteTradingPersistence>();
        builder.Services.TryAddSingleton<IOrderStore>(provider => provider.GetRequiredService<ITradingPersistence>().Orders);
        builder.Services.TryAddSingleton<IOrderOutboxStore>(provider => provider.GetRequiredService<ITradingPersistence>().Outbox);
        builder.Services.TryAddSingleton<ITradingStoreInitializer>(provider => provider.GetRequiredService<ITradingPersistence>().Initializer);
        builder.Services.TryAddSingleton<IMarketBarRepository>(provider =>
            provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IMarketBarRepository>(PersistenceDomain.Risk));
        if (BusinessApplicationCatalog.Includes(builder.Services, BusinessApplication.Trading))
        {
            builder.Services.AddHostedService<OutboxDispatcher>();
        }

        builder.Services.AddHealthChecks()
            .AddCheck<TradingDbHealthCheck>("trading-database")
            .AddCheck<BudgetHealthCheck>("budget");

        if (BusinessApplicationCatalog.Includes(builder.Services, BusinessApplication.Data))
        {
            builder.Services.AddHealthChecks().AddCheck<DataStoresHealthCheck>("data-stores");
        }

        RegisterApiServices(builder);

        var database = new SqliteStore(settings.DatabasePath)
        {
            MonthlyLimitUsd = settings.MonthlyBudgetUsd,
            DailyLimitUsd = settings.DailyBudgetUsd
        };

        builder.Services.AddSingleton(database);
        builder.Services.TryAddSingleton<IRepository>(database);
        builder.Services.TryAddSingleton<IBudgetGuard>(provider =>
            provider.GetRequiredService<IRepository>() as IBudgetGuard
            ?? throw new InvalidOperationException("Register IBudgetGuard explicitly when the selected repository does not provide budget operations."));
    }

    private static void RegisterApiServices(WebApplicationBuilder builder)
    {
        builder.Services.AddControllers().ConfigureApplicationPartManager(manager =>
        {
            manager.ApplicationParts.Clear();
            foreach (var name in BusinessApplicationCatalog.ControllerAssemblies(BusinessApplicationCatalog.GetApplication(builder.Services)))
            {
                manager.ApplicationParts.Add(new AssemblyPart(Assembly.Load(name)));
            }
        });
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
        builder.Services.TryAddSingleton<INewsArticleReader>(provider =>
            provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<INewsArticleReader>(PersistenceDomain.News));
        var secOptions = builder.Configuration.GetSection("SecSources").Get<SecSourceOptions>() ?? new();
        builder.Services.AddHttpClient("sec-sources", client => client.Timeout = TimeSpan.FromMinutes(2))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.TryAddSingleton<ISecReportPersistence>(provider =>
            provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Equity).SecReports);
        builder.Services.TryAddSingleton<ISecReportImporter>(provider => new SecCorporateReportImporter(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient("sec-sources"),
            provider.GetRequiredService<ISecReportPersistence>(), secOptions));
        var databaseConnection = $"Data Source={settings.DatabasePath}";
        builder.Services.AddSingleton(
            new MonthlyDocumentQuota(databaseConnection, filterOptions));
        builder.Services.TryAddSingleton<IMonthlyDocumentQuota>(
            serviceProvider => serviceProvider.GetRequiredService<MonthlyDocumentQuota>());
        builder.Services.TryAddSingleton<IExtractionCache>(
            new SqliteExtractionCache(databaseConnection));
        builder.Services.AddSingleton<DocumentAnalysisService>();

        builder.Services.TryAddKeyedSingleton<IResearchArchive>(PersistenceDomain.News,
            (provider, _) => provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IResearchArchive>(PersistenceDomain.News));
        builder.Services.TryAddSingleton<IResearchArchive>(provider => new FederatedResearchArchive(
            provider.GetRequiredKeyedService<IResearchArchive>(PersistenceDomain.News),
            [provider.GetRequiredKeyedService<IResearchArchive>(PersistenceDomain.Macro), provider.GetRequiredKeyedService<IResearchArchive>(PersistenceDomain.Equity)]));
        foreach (var domain in new[] { PersistenceDomain.Macro, PersistenceDomain.Equity, PersistenceDomain.Risk })
        {
            builder.Services.TryAddKeyedSingleton<IResearchArchive>(domain, (provider, key) =>
                provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IResearchArchive>((PersistenceDomain)key!));
        }
        builder.Services.TryAddSingleton<IMacroVintageStore>(provider =>
            provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IMacroVintageStore>(PersistenceDomain.Macro));
        builder.Services.AddSingleton<IAnalyzedDocumentSink, AnalyzedDocumentSink>();
        builder.Services.AddSingleton<ResearchPipeline>();
        builder.Services.AddSingleton<AutonomousResearchAgent>();
        if (BusinessApplicationCatalog.Includes(builder.Services, BusinessApplication.Research))
        {
            builder.Services.AddHostedService<ResearchWorker>();
        }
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
                serviceProvider.GetRequiredService<ILogger<TwelveDataMarketHistoryProvider>>(),
                builder.Configuration.GetSection("DataHub:TwelveDataHistory").Get<TwelveDataMarketHistoryOptions>());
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
                serviceProvider.GetRequiredService<ILogger<AlpacaMarketHistoryProvider>>(),
                builder.Configuration.GetSection("DataHub:AlpacaHistory").Get<AlpacaMarketHistoryOptions>());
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
        builder.Services.TryAddSingleton<IInstrumentCatalogStore>(provider =>
            provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IInstrumentCatalogStore>(PersistenceDomain.Risk));
        builder.Services.TryAddSingleton<IMarketHistoryProbeStore>(provider =>
            provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IMarketHistoryProbeStore>(PersistenceDomain.Risk));
        builder.Services.TryAddSingleton<ITradingCalendarStore>(provider =>
            provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<ITradingCalendarStore>(PersistenceDomain.Risk));
        builder.Services.TryAddSingleton<IMarketBarRejectionStore>(provider =>
            provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IMarketBarRejectionStore>(PersistenceDomain.Risk));
        builder.Services.AddSingleton(serviceProvider =>
            new MarketHistorySynchronizer(
                serviceProvider.GetRequiredService<IMarketBarRepository>(),
                serviceProvider.GetRequiredService<IHistoricalStore>(),
                marketDataAssets,
                serviceProvider.GetServices<IMarketHistoryProvider>(),
                dataHubOptions.InitialHistoryStart,
                serviceProvider.GetRequiredService<ILogger<MarketHistorySynchronizer>>(),
                serviceProvider.GetRequiredService<InstrumentCatalogSnapshot>(),
                serviceProvider.GetRequiredService<ITradingCalendarStore>(),
                serviceProvider.GetRequiredService<IMarketBarRejectionStore>(),
                probeStore: serviceProvider.GetRequiredService<IMarketHistoryProbeStore>()));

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

        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            builder.Services.TryAddKeyedSingleton<IDocumentCollectionStore>(domain, (provider, key) =>
                provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IDocumentCollectionStore>((PersistenceDomain)key!));
        }
        builder.Services.TryAddSingleton<IDocumentCollectionStore>(provider => provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.News));
        builder.Services.TryAddSingleton<IDataHubStore>(provider =>
            provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IDataHubStore>(PersistenceDomain.Macro));

        builder.Services.AddSingleton(serviceProvider =>
            new FedRssDocumentSynchronizer(serviceProvider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("data-hub"), serviceProvider.GetRequiredService<IWebDocumentFetcher>(), serviceProvider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro), dataHubOptions, serviceProvider.GetRequiredService<ILogger<FedRssDocumentSynchronizer>>()));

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
                serviceProvider.GetRequiredService<ILogger<ExternalDataHub>>(), serviceProvider.GetRequiredService<IDataHubStore>()));

        if (BusinessApplicationCatalog.Includes(builder.Services, BusinessApplication.Data))
        {
            builder.Services.AddHostedService<DataHubWorker>();
        }

        builder.Services.AddSingleton(serviceProvider =>
            new HistoricalDocumentAdapters(serviceProvider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("data-hub"), serviceProvider.GetRequiredService<IDocumentCollectionStore>(), serviceProvider.GetRequiredService<ILogger<HistoricalDocumentAdapters>>()));

        builder.Services.AddSingleton(serviceProvider =>
            new CommonCrawlWarcReader(serviceProvider.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("data-hub"), serviceProvider.GetRequiredService<IDocumentCollectionStore>(), serviceProvider.GetRequiredService<ILogger<CommonCrawlWarcReader>>()));

        builder.Services.AddSingleton<IDocumentIngestionStore>(provider => provider.GetRequiredService<IDocumentCollectionStore>().Ingestion);
        builder.Services.AddSingleton<IDocumentProvenanceStore>(provider => provider.GetRequiredService<IDocumentCollectionStore>().Provenance);
        builder.Services.AddSingleton(serviceProvider => new DocumentIngestionReplayService(serviceProvider.GetRequiredService<IDocumentCollectionStore>(), serviceProvider.GetRequiredService<HistoricalDocumentAdapters>(), serviceProvider.GetRequiredService<CommonCrawlWarcReader>()));

        builder.Services.AddSingleton(serviceProvider =>
            new DiscoveryOrchestrator(
                serviceProvider.GetRequiredService<IResearchArchive>(),
                serviceProvider.GetRequiredService<IDiscoveryRunStore>(),
                serviceProvider.GetRequiredService<DataHubOptions>(),
                serviceProvider.GetRequiredService<IMarketBarRepository>(),
                serviceProvider.GetRequiredService<IReadOnlyList<MarketDataAsset>>(),
                serviceProvider.GetRequiredService<InstrumentCatalogSnapshot>(),
                serviceProvider.GetRequiredService<ITradingCalendarStore>()));
    }

    private static void RegisterFeatureStores(
        WebApplicationBuilder builder,
        ResearchOptions settings,
        string industrialConnection)
    {
        var databaseConnection = $"Data Source={settings.DatabasePath}";

        builder.Services.TryAddSingleton<IHistoricalStore>(_ => CreateHistoricalStore(builder.Configuration, databaseConnection));

        builder.Configuration["DataHub:ConnectionString"] = industrialConnection;
        builder.Services.AddSingleton(new DataHubConnection(industrialConnection));
        builder.Services.TryAddSingleton<INewsCandidateStore>(provider =>
            provider.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<INewsCandidateStore>(PersistenceDomain.News));

        var strategyConfigurationStore = new StrategyConfigurationStore(databaseConnection);
        builder.Services.AddSingleton(strategyConfigurationStore);
        builder.Services.TryAddSingleton<IStrategyConfigurationStore>(strategyConfigurationStore);

        var positionStateStore = new PositionStateStore(databaseConnection);
        builder.Services.AddSingleton(positionStateStore);
        builder.Services.TryAddSingleton<IPositionStateStore>(positionStateStore);

        var predictionStore = new PredictionSqliteStore(industrialConnection);
        builder.Services.AddSingleton(predictionStore);
        builder.Services.TryAddSingleton<IPredictionStore>(predictionStore);
        builder.Services.TryAddSingleton<IDiscoveryRunStore>(new SqliteDiscoveryRunStore(industrialConnection));
        builder.Services.TryAddSingleton<ITrainingDatasetStore>(new SqliteTrainingDatasetStore(industrialConnection));
        builder.Services.TryAddSingleton<IDocumentEvidenceResolver>(provider => new FederatedDocumentEvidenceResolver(
            [provider.GetRequiredService<IDocumentCollectionStore>().Evidence,
                provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro).Evidence,
                provider.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Equity).Evidence]));
        builder.Services.TryAddSingleton<IEventEvidenceStore>(provider => new SqliteEventEvidenceStore(industrialConnection,
            documentaryEvidence: provider.GetRequiredService<IDocumentEvidenceResolver>()));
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

