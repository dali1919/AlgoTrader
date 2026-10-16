using AlgoTrader.Application.Ports;
using AlgoTrader.Persistence;
using AlgoTrader.Domain;
using AlgoTrader.Host;
using AlgoTrader.HostV6;
using AlgoTrader.Persistence.News;
using AlgoTrader.Persistence.Risk;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteSpecialistPersistenceProvider : ISpecialistPersistenceProvider
{
    private readonly SpecialistDatabaseOptions _options;
    private readonly string? _legacyConnection;
    private readonly Dictionary<(PersistenceDomain Domain, Type Contract), object> _stores = new();

    public SqliteSpecialistPersistenceProvider(SpecialistDatabaseOptions options) : this(options, null)
    {
    }

    public SqliteSpecialistPersistenceProvider(SpecialistDatabaseOptions options, string? legacyConnection, DocumentTextStorageOptions? textOptions = null,
        ILoggerFactory? loggerFactory = null)
    {
        options.Validate();
        _options = options;
        _legacyConnection = legacyConnection;
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            var connection = options.Connection(domain);
            Add<IDocumentCollectionStore>(domain, new SqliteDocumentCollectionStore(connection, textOptions, domain == PersistenceDomain.News));
            Add<IResearchArchive>(domain, new ResearchArchive(connection, textOptions?.Storage));
            Add<IAgentContractStore>(domain, new SqliteAgentContractStore(connection));
            Add<IAnalysisInputVerifier>(domain, new SqliteAnalysisInputVerifier(connection));
            Add<IInputSnapshotStoreFactory>(domain, new SqliteInputSnapshotStoreFactory(connection));
            Add<IInputSnapshotStore>(domain, new SqliteInputSnapshotStore(connection));
            Add<INativeSourceVersionReader>(domain, new SqliteNativeSourceVersionReader(connection));
        }
        Add<IDataHubStore>(PersistenceDomain.Macro, new SqliteDataHubStore(options.Connection(PersistenceDomain.Macro), options.Connection(PersistenceDomain.News)));
        Add<IMacroVintageStore>(PersistenceDomain.Macro, new MacroVintageStore(options.Connection(PersistenceDomain.Macro)));
        Add<INewsCandidateStore>(PersistenceDomain.News, new NewsCandidateStore(options.Connection(PersistenceDomain.News)));
        Add<INewsArticleReader>(PersistenceDomain.News, new SqliteNewsArticleReader(options.Connection(PersistenceDomain.News)));
        var macroStore = new SqliteMacroSourceStore(options.Connection(PersistenceDomain.Macro));
        Add<IMacroVintageReader>(PersistenceDomain.Macro, macroStore);
        Add<AlgoTrader.Persistence.Macro.IMacroSourceStore>(PersistenceDomain.Macro, macroStore);
        var equityStore = new SqliteCorporateReportStore(options.Connection(PersistenceDomain.Equity));
        Add<ICorporateReportReader>(PersistenceDomain.Equity, equityStore);
        Add<AlgoTrader.Persistence.Equity.ICorporateReportStore>(PersistenceDomain.Equity, equityStore);
        var newsStore = new SqliteNewsSourceStore(options.Connection(PersistenceDomain.News));
        Add<INewsEventReader>(PersistenceDomain.News, newsStore);
        Add<AlgoTrader.Persistence.News.INewsSourceStore>(PersistenceDomain.News, newsStore);
        Add<INewsModelCache>(PersistenceDomain.News, new SqliteNewsModelCache(options.Connection(PersistenceDomain.News)));
        Add<IMarketBarRepository>(PersistenceDomain.Risk, new AdoMarketBarRepository(options.Connection(PersistenceDomain.Risk),
            (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<AdoMarketBarRepository>()));
        Add<IMarketObservationReader>(PersistenceDomain.Risk, new SqliteMarketObservationReader(options.Connection(PersistenceDomain.Risk)));
        Add<IInstrumentCatalogStore>(PersistenceDomain.Risk, new SqliteInstrumentCatalogStore(options.Connection(PersistenceDomain.Risk)));
        Add<IMarketBarRejectionStore>(PersistenceDomain.Risk, new SqliteMarketBarRejectionStore(options.Connection(PersistenceDomain.Risk)));
        Add<IMarketHistoryProbeStore>(PersistenceDomain.Risk, new SqliteMarketHistoryProbeStore(options.Connection(PersistenceDomain.Risk)));
        Add<ITradingCalendarStore>(PersistenceDomain.Risk, new SqliteTradingCalendarStore(options.Connection(PersistenceDomain.Risk)));
        Add<IRiskFeatureStore>(PersistenceDomain.Risk, new SqliteRiskFeatureStore(options.Connection(PersistenceDomain.Risk)));
    }

    private void Add<T>(PersistenceDomain domain, T store) where T : class => _stores.Add((domain, typeof(T)), store);

    public T Resolve<T>(PersistenceDomain domain) where T : class =>
        _stores.TryGetValue((domain, typeof(T)), out var store) ? (T)store
            : throw new InvalidOperationException($"No {typeof(T).Name} provider registered for {domain}.");

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        // Check every existing scope before migration or initialization changes any scope.
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            await SqliteDatabaseIntegrity.VerifyExistingAsync(_options.Connection(domain), domain.ToString(), cancellationToken);
        }
        if (_legacyConnection is not null)
        {
            await SqliteDatabaseIntegrity.VerifyExistingAsync(_legacyConnection, "Legacy", cancellationToken);
            await LegacySpecialistMigration.MigrateAsync(_legacyConnection, _options, cancellationToken);
        }
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_options.Paths[domain]))!);
            await SqliteSpecialistIdentity.VerifyAsync(_options.Connection(domain), domain, cancellationToken);
            await Resolve<IAgentContractStore>(domain).InitializeAsync(cancellationToken);
            await ((SqliteInputSnapshotStore)Resolve<IInputSnapshotStore>(domain)).InitializeAsync(cancellationToken);
        }
        await ((SqliteMacroSourceStore)Resolve<IMacroVintageReader>(PersistenceDomain.Macro)).InitializeAsync(cancellationToken);
        await ((SqliteCorporateReportStore)Resolve<ICorporateReportReader>(PersistenceDomain.Equity)).InitializeAsync(cancellationToken);
        await ((SqliteNewsSourceStore)Resolve<INewsEventReader>(PersistenceDomain.News)).InitializeAsync(cancellationToken);
        await Resolve<INewsModelCache>(PersistenceDomain.News).InitializeAsync(cancellationToken);
        await Resolve<IRiskFeatureStore>(PersistenceDomain.Risk).InitializeAsync(cancellationToken);
        await Resolve<IInstrumentCatalogStore>(PersistenceDomain.Risk).InitializeAsync(cancellationToken);
        await Resolve<IMarketBarRejectionStore>(PersistenceDomain.Risk).InitializeAsync(cancellationToken);
        await Resolve<IMarketHistoryProbeStore>(PersistenceDomain.Risk).InitializeAsync(cancellationToken);
        await Resolve<ITradingCalendarStore>(PersistenceDomain.Risk).InitializeAsync(cancellationToken);
        await new MarketRevisionJournal(_options.Connection(PersistenceDomain.Risk)).InitializeAsync(cancellationToken);
        var riskOptions = new DbContextOptionsBuilder<TradingDbContext>()
            .UseSqlite(_options.Connection(PersistenceDomain.Risk)).Options;
        await using var riskDatabase = new TradingDbContext(riskOptions);
        await DatabaseBootstrap.InitializeAsync(riskDatabase, cancellationToken);
        await new MarketAdjustedCloseSchema(_options.Connection(PersistenceDomain.Risk)).InitializeAsync(cancellationToken);
        if (_legacyConnection is not null)
        {
            await LegacyMarketHistoryTransfer.CopyAsync(_legacyConnection, _options.Connection(PersistenceDomain.Risk), cancellationToken);
        }
    }
}
