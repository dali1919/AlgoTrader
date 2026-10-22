using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Technical.ML;

public sealed class TechnicalMlWorker(ITechnicalMlJobSource source, ITechnicalMlPipeline pipeline,
    TechnicalMlWorkerOptions options, ILogger<TechnicalMlWorker> logger) : BackgroundService
{
    public async Task<TechnicalMlPipelineResult?> RunOnceAsync(CancellationToken cancellationToken)
    {
        var job = await source.ReadAsync(cancellationToken);
        if (job is null)
        {
            return null;
        }
        var result = await pipeline.RunAsync(job.Request, job.NewOutputDirectory, cancellationToken: cancellationToken);
        logger.LogInformation("Technical ML research cycle completed with status {Status}", result.Status);
        return result;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        options.Validate();
        using var timer = new PeriodicTimer(options.Interval);
        try
        {
            do
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Technical ML research cycle failed; the current registry remains authoritative");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Technical ML worker stopped");
        }
    }
}
