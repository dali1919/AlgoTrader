using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.HostV6;

public sealed class DataHubWorker(ExternalDataHub hub, DataHubOptions options, ILogger<DataHubWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            logger.LogInformation("External data synchronization disabled");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(60, options.IntervalMinutes)));
        do
        {
            try
            {
                var report = await hub.SynchronizeAsync(stoppingToken);
                logger.LogInformation("Data sync: {Bars} bars {Macro} macro {News} news; {Errors} failures", report.Bars, report.MacroObservations, report.NewsCandidates, report.Errors.Length);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                logger.LogError(e, "Data sync cycle failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
