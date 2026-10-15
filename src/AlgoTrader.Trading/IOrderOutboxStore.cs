namespace AlgoTrader.Trading;

public interface IOrderOutboxStore
{
    Task<IReadOnlyList<OrderOutboxMessage>> ReadPendingAsync(int limit, CancellationToken cancellationToken);
    Task AcknowledgeAsync(IReadOnlyList<Guid> ids, DateTime processedUtc, CancellationToken cancellationToken);
}
