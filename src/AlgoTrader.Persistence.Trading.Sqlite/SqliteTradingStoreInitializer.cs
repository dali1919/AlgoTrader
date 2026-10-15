using AlgoTrader.Trading;
using Microsoft.EntityFrameworkCore;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteTradingStoreInitializer(IDbContextFactory<TradingDbContext> factory) : ITradingStoreInitializer
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var database = await factory.CreateDbContextAsync(cancellationToken);
        await DatabaseBootstrap.InitializeAsync(database, cancellationToken);
        await database.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);
        await database.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=30000;", cancellationToken);
    }
}
