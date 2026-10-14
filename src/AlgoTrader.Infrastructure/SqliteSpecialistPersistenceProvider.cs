using AlgoTrader.Application.Ports;
using AlgoTrader.Persistence;
using AlgoTrader.Persistence.News;
using AlgoTrader.Persistence.Risk;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteSpecialistPersistenceProvider : ISpecialistPersistenceProvider
{
    private readonly SpecialistDatabaseOptions _options;
    private readonly Dictionary<(PersistenceDomain Domain, Type Contract), object> _stores = new();

    public SqliteSpecialistPersistenceProvider(SpecialistDatabaseOptions options)
    {
        options.Validate();
        _options = options;
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            var connection = options.Connection(domain);
            Add<IAgentContractStore>(domain, new SqliteAgentContractStore(connection));
            Add<IInputSnapshotStore>(domain, new SqliteInputSnapshotStore(connection));
            Add<INativeSourceVersionReader>(domain, new SqliteNativeSourceVersionReader(connection));
        }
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
        Add<IMarketObservationReader>(PersistenceDomain.Risk, new SqliteMarketObservationReader(options.Connection(PersistenceDomain.Risk)));
        Add<IInstrumentCatalogStore>(PersistenceDomain.Risk, new SqliteInstrumentCatalogStore(options.Connection(PersistenceDomain.Risk)));
        Add<ITradingCalendarStore>(PersistenceDomain.Risk, new SqliteTradingCalendarStore(options.Connection(PersistenceDomain.Risk)));
        Add<IRiskFeatureStore>(PersistenceDomain.Risk, new SqliteRiskFeatureStore(options.Connection(PersistenceDomain.Risk)));
    }

    private void Add<T>(PersistenceDomain domain, T store) where T : class => _stores.Add((domain, typeof(T)), store);

    public T Resolve<T>(PersistenceDomain domain) where T : class =>
        _stores.TryGetValue((domain, typeof(T)), out var store) ? (T)store
            : throw new InvalidOperationException($"No {typeof(T).Name} provider registered for {domain}.");

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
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
        await Resolve<ITradingCalendarStore>(PersistenceDomain.Risk).InitializeAsync(cancellationToken);
        await new MarketRevisionJournal(_options.Connection(PersistenceDomain.Risk)).InitializeAsync(cancellationToken);
    }
}
