using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;

namespace AlgoTrader.Technical.ML.Tests;

public sealed class TechnicalWorkerTests
{
    [Test]
    public async Task Worker_ExplicitSourceAndCancellation_RunsPipelineAndStopsCleanly()
    {
        var source = new JobSource();
        var pipeline = new Pipeline();
        using var worker = new TechnicalMlWorker(source, pipeline, new(), NullLogger<TechnicalMlWorker>.Instance);

        Assert.That(await worker.RunOnceAsync(CancellationToken.None), Is.Null);
        source.Job = new(new("fixture", [], new(), [], TechnicalArchitectureTests.At(10)), "new-output");
        Assert.That((await worker.RunOnceAsync(CancellationToken.None))!.Status, Is.EqualTo("NotDue"));
        await worker.StartAsync(CancellationToken.None);
        await worker.StopAsync(CancellationToken.None);

        Assert.That(pipeline.Calls, Is.GreaterThanOrEqualTo(2));
        Assert.Throws<ArgumentException>(() => new TechnicalMlWorkerOptions(TimeSpan.FromSeconds(1)).Validate());
    }

    [Test]
    public void Services_ExplicitWorkerRegistration_ResolvesWithoutActivatingTraining()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTechnicalMachineLearning();
        services.AddSingleton<ITechnicalMlPipeline>(new Pipeline());
        services.AddTechnicalMlWorker<JobSource>();

        using var provider = services.BuildServiceProvider();

        Assert.That(provider.GetRequiredService<ITechnicalMlPredictor>(), Is.TypeOf<TechnicalMlPredictor>());
        Assert.That(provider.GetServices<IHostedService>().Single(), Is.TypeOf<TechnicalMlWorker>());
    }

    private sealed class JobSource : ITechnicalMlJobSource
    {
        public TechnicalMlJob? Job { get; set; }
        public Task<TechnicalMlJob?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(Job);
    }

    private sealed class Pipeline : ITechnicalMlPipeline
    {
        public int Calls { get; private set; }
        public Task<TechnicalMlPipelineResult> RunAsync(TechnicalMlCampaignRequest request, string newOutputDirectory,
            MlPromotionPolicy? promotionPolicy = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new TechnicalMlPipelineResult("NotDue", null, null, 0, null));
        }
    }
}
