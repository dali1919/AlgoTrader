using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using AlgoTrader.Quant;
using AlgoTrader.Trading;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

public sealed class ResearchWorker(ResearchPipeline pipeline, IOptions<ResearchOptions> options, ILogger<ResearchWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var o = options.Value;
        if (!o.Enabled)
        {
            log.LogInformation("Research disabled. Set Research__Enabled=true to start.");
            return;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await pipeline.RunAsync(new ResearchMission("monetary-policy", o.Query, 5), cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Research mission failed");
            }

            await Task.Delay(TimeSpan.FromMinutes(Math.Max(15, o.IntervalMinutes)), cancellationToken);
        }
    }
}
