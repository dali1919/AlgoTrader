using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class MarketPriceQualityTests
{
    [TestCase("open", double.NaN)]
    [TestCase("high", double.NaN)]
    [TestCase("high", double.PositiveInfinity)]
    [TestCase("low", double.NaN)]
    public async Task UpsertAsync_NonfiniteOhlcRejectsWholeBatchBeforeDatabaseIO(string field, double value)
    {
        await using var database = SqliteTestDatabase.Create(nameof(MarketPriceQualityTests));
        await using (var db = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options))
        {
            await DatabaseBootstrap.InitializeAsync(db, CancellationToken.None);
        }

        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var good = new MarketBarInput("A", new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), 100, 110, 90, 101, 1000, "Provider");
        var invalid = good with { Symbol = "B" };
        invalid = field switch { "open" => invalid with { Open = value }, "high" => invalid with { High = value }, _ => invalid with { Low = value } };

        Assert.ThrowsAsync<ArgumentException>(() => repository.UpsertAsync([good, invalid], CancellationToken.None));

        Assert.That(await repository.ReadAsync("A", good.TimestampUtc.AddDays(-1), good.TimestampUtc.AddDays(1), 10, CancellationToken.None), Is.Empty);
    }
}
