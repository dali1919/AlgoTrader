using AlgoTrader.Trading;
using Microsoft.EntityFrameworkCore;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteTradingPersistence(IDbContextFactory<TradingDbContext> factory) : ITradingPersistence
{
    public IOrderStore Orders { get; } = new EfTradingRepository(factory);
    public IOrderOutboxStore Outbox { get; } = new SqliteOrderOutboxStore(factory);
    public ITradingStoreInitializer Initializer { get; } = new SqliteTradingStoreInitializer(factory);

    public async Task<bool> CanConnectAsync(CancellationToken cancellationToken)
    {
        await using var database = await factory.CreateDbContextAsync(cancellationToken);
        return await database.Database.CanConnectAsync(cancellationToken);
    }
}
