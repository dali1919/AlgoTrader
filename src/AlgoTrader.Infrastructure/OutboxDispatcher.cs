using AlgoTrader.Trading;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public sealed class OutboxDispatcher(IOrderOutboxStore outbox, ILogger<OutboxDispatcher> log) : BackgroundService
{
    // Default handler records dispatch for internal consumers; replace with broker publisher for distributed deployments.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try
            {
                await DispatchOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Outbox dispatcher iteration failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<int> DispatchOnceAsync(CancellationToken cancellationToken)
    {
        var pending = await outbox.ReadPendingAsync(50, cancellationToken);
        foreach (var item in pending)
        {
            // At-least-once internal event log. Not a durable external broker acknowledgment.
            log.LogInformation("Outbox event {EventId} type {EventType}", item.Id, item.EventType);
        }

        await outbox.AcknowledgeAsync(pending.Select(item => item.Id).ToArray(), DateTime.UtcNow, cancellationToken);
        return pending.Count;
    }
}
