using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public static class ResilientHttp
{
    // Retry only safe/idempotent requests. No retry for POST orders or non-idempotent mutations.
    public static async Task<HttpResponseMessage> GetAsync(HttpClient client, Uri uri, ILogger logger, CancellationToken ct, int maxAttempts=4)
    {
        if (maxAttempts is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        for (int attempt=1; ; attempt++)
        {
            HttpResponseMessage? response=null;
            try
            {
                response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);
                if (!Transient(response.StatusCode) || attempt==maxAttempts) return response;
                var delay=Delay(response.Headers.RetryAfter,attempt);
                logger.LogWarning("HTTP {Status} from {Host}; retry {Attempt}/{Max} in {DelayMs}ms",(int)response.StatusCode,uri.Host,attempt,maxAttempts,delay.TotalMilliseconds);
                response.Dispose(); await Task.Delay(delay,ct);
            }
            catch (HttpRequestException ex) when(attempt<maxAttempts && !ct.IsCancellationRequested)
            {
                var delay=Delay(null,attempt); logger.LogWarning(ex,"HTTP transient failure at {Host}; retry {Attempt}",uri.Host,attempt);await Task.Delay(delay,ct);
            }
        }
    }
    private static bool Transient(HttpStatusCode s)=>s is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout || (int)s>=500;
    private static TimeSpan Delay(RetryConditionHeaderValue? retry,int attempt)
    {
        if(retry?.Delta is { } d) return TimeSpan.FromMilliseconds(Math.Clamp(d.TotalMilliseconds,100,30_000));
        if(retry?.Date is { } date) return TimeSpan.FromMilliseconds(Math.Clamp((date-DateTimeOffset.UtcNow).TotalMilliseconds,100,30_000));
        return TimeSpan.FromMilliseconds(Math.Min(10_000,250*Math.Pow(2,attempt-1))+RandomNumberGenerator.GetInt32(0,250));
    }
}

public sealed class OutboxDispatcher(IServiceScopeFactory scopes, ILogger<OutboxDispatcher> log) : BackgroundService
{
    // Default handler records dispatch for internal consumers; replace with broker publisher for distributed deployments.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try { await DispatchOnceAsync(stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
            catch(Exception ex) { log.LogError(ex,"Outbox dispatcher iteration failed"); }
        } while(await timer.WaitForNextTickAsync(stoppingToken));
    }
    public async Task<int> DispatchOnceAsync(CancellationToken ct)
    {
        using var scope=scopes.CreateScope(); var factory=scope.ServiceProvider.GetRequiredService<IDbContextFactory<TradingDbContext>>();
        await using var db=await factory.CreateDbContextAsync(ct);
        var pending=await db.Outbox.Where(x=>x.ProcessedUtc==null && x.Attempts<10).OrderBy(x=>x.CreatedUtc).Take(50).ToListAsync(ct);
        foreach(var item in pending)
        {
            // At-least-once internal event log. Not a durable external broker acknowledgment.
            log.LogInformation("Outbox event {EventId} type {EventType}",item.Id,item.EventType);
            item.Attempts++;item.ProcessedUtc=DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct); return pending.Count;
    }
}

public sealed class TradingDbHealthCheck(IDbContextFactory<TradingDbContext> factory) : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context, CancellationToken ct=default)
    {
        try { await using var db=await factory.CreateDbContextAsync(ct);return await db.Database.CanConnectAsync(ct)
            ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("SQLite reachable")
            : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("SQLite unavailable"); }
        catch(Exception e){return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("SQLite check failed",e);}
    }
}
