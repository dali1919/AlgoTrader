namespace AlgoTrader.Persistence;

public interface ISpecialistPersistenceProvider
{
    T Resolve<T>(PersistenceDomain domain) where T : class;
    Task InitializeAsync(CancellationToken cancellationToken);
}
