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
public sealed class InstrumentEntity { public string Symbol { get; set; } = ""; public string Currency { get; set; } = "USD"; public string Exchange { get; set; } = ""; }
public sealed class StrategyRunEntity { public Guid Id { get; set; } = Guid.NewGuid(); public string StrategyId { get; set; } = ""; public DateTime StartedUtc { get; set; } public DateTime? FinishedUtc { get; set; } public string Status { get; set; } = "Running"; public string? Error { get; set; } }
public sealed class OrderEntity { public Guid Id { get; set; } = Guid.NewGuid(); public string ClientOrderId { get; set; } = ""; public string Symbol { get; set; } = ""; public decimal Quantity { get; set; } public decimal? LimitPrice { get; set; } public string Side { get; set; } = ""; public string Status { get; set; } = "Pending"; public DateTime CreatedUtc { get; set; } = DateTime.UtcNow; }
public sealed class OutboxEntity { public Guid Id { get; set; } = Guid.NewGuid(); public string EventType { get; set; } = ""; public string JsonPayload { get; set; } = ""; public DateTime CreatedUtc { get; set; } = DateTime.UtcNow; public DateTime? ProcessedUtc { get; set; } public int Attempts { get; set; } }
public sealed class MarketBarEntity { public string Symbol { get; set; } = ""; public DateTimeOffset TimestampUtc { get; set; } public double Open { get; set; } public double High { get; set; } public double Low { get; set; } public double Close { get; set; } public double Volume { get; set; } }

public sealed class EfTradingRepository(IDbContextFactory<TradingDbContext> factory)
{
    // Transactional outbox: order intent and event committed together; no external call inside DB transaction.
    public async Task<bool> InsertOrderIntentAsync(OrderEntity order, string eventJson, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(order.ClientOrderId) || order.Quantity <= 0 || string.IsNullOrWhiteSpace(order.Symbol))
            throw new ArgumentException("Invalid order intent");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await db.Orders.AnyAsync(x => x.ClientOrderId == order.ClientOrderId, ct)) return false;
        db.Orders.Add(order);
        db.Outbox.Add(new OutboxEntity { EventType = "OrderIntentCreated", JsonPayload = eventJson });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return true; }
        catch (DbUpdateException) when (!ct.IsCancellationRequested) { await tx.RollbackAsync(ct); return false; }
    }
    public async Task<IReadOnlyList<OrderEntity>> RecentOrdersAsync(int take, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Orders.AsNoTracking().OrderByDescending(x => x.CreatedUtc).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
    }
}

public sealed record MarketBarInput(string Symbol, DateTimeOffset TimestampUtc, double Open, double High, double Low, double Close, double Volume);
public sealed class AdoMarketBarRepository(string connectionString, ILogger<AdoMarketBarRepository> log)
{
    // Single writer transaction and prepared parameterized command. SQLite WAL permits concurrent readers.
    public async Task<int> UpsertAsync(IReadOnlyList<MarketBarInput> bars, CancellationToken ct)
    {
        if (bars.Count > 100_000) throw new ArgumentOutOfRangeException(nameof(bars));
        foreach (var b in bars)
            if (string.IsNullOrWhiteSpace(b.Symbol) || b.Symbol.Length > 32 || b.Open <= 0 || b.High < Math.Max(b.Open, b.Close) || b.Low > Math.Min(b.Open, b.Close) || b.Low <= 0 || b.Volume < 0 || !double.IsFinite(b.Close) || !double.IsFinite(b.Volume))
                throw new ArgumentException("Invalid OHLCV bar");
        await using var c = new SqliteConnection(connectionString);
        await c.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using var cmd = c.CreateCommand(); cmd.Transaction = (SqliteTransaction)tx;
        cmd.CommandText = "INSERT INTO MarketBars (Symbol,TimestampUtc,Open,High,Low,Close,Volume) VALUES ($s,$t,$o,$h,$l,$c,$v) ON CONFLICT(Symbol,TimestampUtc) DO UPDATE SET Open=excluded.Open,High=excluded.High,Low=excluded.Low,Close=excluded.Close,Volume=excluded.Volume";
        var pS=cmd.Parameters.Add("$s",SqliteType.Text); var pT=cmd.Parameters.Add("$t",SqliteType.Text);
        var pO=cmd.Parameters.Add("$o",SqliteType.Real);var pH=cmd.Parameters.Add("$h",SqliteType.Real);var pL=cmd.Parameters.Add("$l",SqliteType.Real);var pC=cmd.Parameters.Add("$c",SqliteType.Real);var pV=cmd.Parameters.Add("$v",SqliteType.Real);
        cmd.Prepare();
        foreach (var b in bars)
        {
            pS.Value=b.Symbol.ToUpperInvariant();pT.Value=b.TimestampUtc.ToUniversalTime().ToString("O",CultureInfo.InvariantCulture);
            pO.Value=b.Open;pH.Value=b.High;pL.Value=b.Low;pC.Value=b.Close;pV.Value=b.Volume;
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        log.LogInformation("Upserted {BarCount} OHLCV rows", bars.Count);
        return bars.Count;
    }
    public async Task<IReadOnlyList<MarketBarInput>> ReadAsync(string symbol, DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(symbol) || to < from) throw new ArgumentException("Invalid query");
        await using var c = new SqliteConnection(connectionString); await c.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT Symbol,TimestampUtc,Open,High,Low,Close,Volume FROM MarketBars WHERE Symbol=$s AND TimestampUtc >= $f AND TimestampUtc <= $t ORDER BY TimestampUtc LIMIT $n";
        cmd.Parameters.AddWithValue("$s",symbol.ToUpperInvariant());cmd.Parameters.AddWithValue("$f",from.ToUniversalTime().ToString("O"));cmd.Parameters.AddWithValue("$t",to.ToUniversalTime().ToString("O"));cmd.Parameters.AddWithValue("$n",Math.Clamp(limit,1,100_000));
        var result=new List<MarketBarInput>(); await using var r=await cmd.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))result.Add(new(r.GetString(0),DateTimeOffset.Parse(r.GetString(1),CultureInfo.InvariantCulture),r.GetDouble(2),r.GetDouble(3),r.GetDouble(4),r.GetDouble(5),r.GetDouble(6)));
        return result;
    }
}
