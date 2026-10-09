using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;
public sealed class EfTradingRepository(IDbContextFactory<TradingDbContext> factory)
{
    // Transactional outbox: order intent and event committed together; no external call inside DB transaction.
    public async Task<bool> InsertOrderIntentAsync(OrderEntity order, string eventJson, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(order.ClientOrderId) || order.Quantity <= 0 || string.IsNullOrWhiteSpace(order.Symbol))
        {
            throw new ArgumentException("Invalid order intent");
        }

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await db.Orders.AnyAsync(x => x.ClientOrderId == order.ClientOrderId, ct))
        {
            return false;
        }

        db.Orders.Add(order);
        db.Outbox.Add(new OutboxEntity { EventType = "OrderIntentCreated", JsonPayload = eventJson });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch (DbUpdateException) when (!ct.IsCancellationRequested)
        {
            await tx.RollbackAsync(ct);
            return false;
        }
    }

    public async Task<IReadOnlyList<OrderEntity>> RecentOrdersAsync(int take, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Orders.AsNoTracking().OrderByDescending(x => x.CreatedUtc).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
    }
}
