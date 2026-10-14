using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

// EF Core owns transactional metadata and the outbox; ADO.NET owns bulk market time-series.
public sealed class TradingDbContext(DbContextOptions<TradingDbContext> options) : DbContext(options)
{
    public DbSet<InstrumentEntity> Instruments => Set<InstrumentEntity>();
    public DbSet<StrategyRunEntity> StrategyRuns => Set<StrategyRunEntity>();
    public DbSet<OrderEntity> Orders => Set<OrderEntity>();
    public DbSet<OutboxEntity> Outbox => Set<OutboxEntity>();
    public DbSet<MarketBarEntity> MarketBars => Set<MarketBarEntity>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<InstrumentEntity>().HasKey(x => x.Symbol);
        m.Entity<StrategyRunEntity>().HasIndex(x => new { x.StrategyId, x.StartedUtc });
        m.Entity<OrderEntity>().HasIndex(x => x.ClientOrderId).IsUnique();
        m.Entity<OutboxEntity>().HasIndex(x => new { x.ProcessedUtc, x.CreatedUtc });
        m.Entity<MarketBarEntity>().HasKey(x => new { x.Symbol, x.TimestampUtc });
        m.Entity<MarketBarEntity>().HasIndex(x => x.TimestampUtc);
    }
}
