using AlgoTrader.Trading;
using Microsoft.EntityFrameworkCore;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteOrderOutboxStore(IDbContextFactory<TradingDbContext> factory) : IOrderOutboxStore
{
    public async Task<IReadOnlyList<OrderOutboxMessage>> ReadPendingAsync(int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 500)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Outbox.AsNoTracking().Where(item => item.ProcessedUtc == null && item.Attempts < 10)
            .OrderBy(item => item.CreatedUtc).Take(limit)
            .Select(item => new OrderOutboxMessage(item.Id, item.EventType, item.JsonPayload, item.CreatedUtc, item.Attempts))
            .ToListAsync(cancellationToken);
    }

    public async Task AcknowledgeAsync(IReadOnlyList<Guid> ids, DateTime processedUtc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ids.Count > 500 || ids.Any(id => id == Guid.Empty))
        {
            throw new ArgumentException("Invalid outbox acknowledgment batch.");
        }
        if (ids.Count == 0)
        {
            return;
        }
        var selected = ids.Distinct().ToArray();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var pending = await db.Outbox.Where(item => selected.Contains(item.Id) && item.ProcessedUtc == null).ToListAsync(cancellationToken);
        foreach (var item in pending)
        {
            item.Attempts++;
            item.ProcessedUtc = processedUtc;
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
