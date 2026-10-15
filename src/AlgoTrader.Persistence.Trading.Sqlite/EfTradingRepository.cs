using System.Text.Json;
using AlgoTrader.Trading;
using Microsoft.EntityFrameworkCore;

namespace AlgoTrader.Infrastructure;

public sealed class EfTradingRepository(IDbContextFactory<TradingDbContext> factory) : IOrderStore
{
    // Transactional outbox: order intent and event committed together; no external call inside DB transaction.
    public async Task<bool> InsertOrderIntentAsync(TradingOrder order, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(order.ClientOrderId) || order.Quantity <= 0 || string.IsNullOrWhiteSpace(order.Symbol))
        {
            throw new ArgumentException("Invalid order intent");
        }

        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.Orders.AnyAsync(x => x.ClientOrderId == order.ClientOrderId, cancellationToken))
        {
            return false;
        }

        var entity = new OrderEntity
        {
            Id = order.Id,
            ClientOrderId = order.ClientOrderId,
            Symbol = order.Symbol,
            Quantity = order.Quantity,
            LimitPrice = order.LimitPrice,
            Side = order.Side,
            Status = order.Status,
            CreatedUtc = order.CreatedUtc
        };
        db.Orders.Add(entity);
        // EF generates a key for an explicitly empty Guid; the event must retain the persisted identity.
        db.Outbox.Add(new OutboxEntity { EventType = "OrderIntentCreated", JsonPayload = JsonSerializer.Serialize(order with { Id = entity.Id }) });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException) when (!cancellationToken.IsCancellationRequested)
        {
            await tx.RollbackAsync(cancellationToken);
            return false;
        }
    }

    public async Task<IReadOnlyList<TradingOrder>> RecentOrdersAsync(int take, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Orders.AsNoTracking().OrderByDescending(x => x.CreatedUtc).Take(Math.Clamp(take, 1, 500))
            .Select(order => new TradingOrder
            {
                Id = order.Id,
                ClientOrderId = order.ClientOrderId,
                Symbol = order.Symbol,
                Quantity = order.Quantity,
                LimitPrice = order.LimitPrice,
                Side = order.Side,
                Status = order.Status,
                CreatedUtc = order.CreatedUtc
            }).ToListAsync(cancellationToken);
    }
}
