using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public sealed class OutboxDispatcher(IServiceScopeFactory scopes, ILogger<OutboxDispatcher> log) : BackgroundService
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
        using var scope = scopes.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<TradingDbContext>>();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var pending = await db.Outbox.Where(x => x.ProcessedUtc == null && x.Attempts < 10).OrderBy(x => x.CreatedUtc).Take(50).ToListAsync(cancellationToken);
        foreach (var item in pending)
        {
            // At-least-once internal event log. Not a durable external broker acknowledgment.
            log.LogInformation("Outbox event {EventId} type {EventType}", item.Id, item.EventType);
            item.Attempts++;
            item.ProcessedUtc = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(cancellationToken);
        return pending.Count;
    }
}
