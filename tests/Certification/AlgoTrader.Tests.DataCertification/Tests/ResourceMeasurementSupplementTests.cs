using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("QuantSupplement")]
[Category("Lot4Measured")]
[Category("Offline")]
[NonParallelizable]
public sealed class ResourceMeasurementSupplementTests
{
    [Test]
    [Property("Requirement", "DBR-092,DBR-097")]
    public async Task UpsertAsync_HundredThousandRowsAndThreeReplays_MeasuresResourcesWithoutRevisionDriftAsync()
    {
        // Arrange
        await using var database = await CreateDatabaseAsync();
        var bars = Enumerable.Range(0, 100000).Select(Bar).ToArray();
        var repository = Repository(database);
        var elapsed = new List<double>();
        var residentPeaks = new List<long>();
        var managedPeaks = new List<long>();
        var cpu = new List<double?>();
        var nativeTelemetryErrors = new ConcurrentBag<string>();
        var nativeTelemetryAvailable = new List<bool>();
        var originalIds = Array.Empty<string>();
        var process = Process.GetCurrentProcess();

        // Act
        for (var replay = 0; replay < 4; replay++)
        {
            long peakResident = 0;
            long peakManaged = GC.GetTotalMemory(false);
            using var stopSampling = new CancellationTokenSource();
            var sampler = Task.Run(async () =>
            {
                using var samplerProcess = Process.GetCurrentProcess();
                while (!stopSampling.IsCancellationRequested)
                {
                    peakResident = Math.Max(peakResident, ReadResidentBytes(samplerProcess, nativeTelemetryErrors));
                    peakManaged = Math.Max(peakManaged, GC.GetTotalMemory(false));
                    await Task.Delay(10);
                }
            });
            var cpuBefore = ReadCpuSeconds(process, nativeTelemetryErrors);
            var watch = Stopwatch.StartNew();
            try
            {
                var result = await repository.UpsertWithResultAsync(bars, CancellationToken.None);
                Assert.That(result.Inserted, Is.EqualTo(replay == 0 ? bars.Length : 0));
                Assert.That(result.Updated, Is.Zero);
                Assert.That(result.Unchanged, Is.EqualTo(replay == 0 ? 0 : bars.Length));
                var revisions = await repository.ReadRevisionsAsync("MEASURE", DateTimeOffset.MaxValue, CancellationToken.None);
                var ids = revisions.Select(row => row.Id).Order(StringComparer.Ordinal).ToArray();
                Assert.That(ids, Has.Length.EqualTo(bars.Length));
                if (replay == 0)
                {
                    originalIds = ids;
                }
                else
                {
                    Assert.That(ids, Is.EqualTo(originalIds), "Replay must preserve every immutable revision identity.");
                }
                Assert.That(await repository.ReadAsync("MEASURE", DateTimeOffset.MinValue, DateTimeOffset.MaxValue,
                    100000, CancellationToken.None), Is.EqualTo(bars));
            }
            finally
            {
                stopSampling.Cancel();
                await sampler;
            }
            elapsed.Add(watch.Elapsed.TotalSeconds);
            var cpuSeconds = ReadCpuSeconds(process, nativeTelemetryErrors) - cpuBefore;
            cpu.Add(cpuSeconds);
            var telemetryAvailable = cpuSeconds > 0 && peakResident >= 16 * 1024 * 1024;
            nativeTelemetryAvailable.Add(telemetryAvailable);
            residentPeaks.Add(peakResident);
            managedPeaks.Add(peakManaged);

            // Assert: bounded workload; measurements are local observations, not deployment SLAs.
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(120)));
            Assert.That(peakManaged, Is.GreaterThan(0).And.LessThan(2L * 1024 * 1024 * 1024));
            if (telemetryAvailable)
            {
                Assert.That(peakResident, Is.LessThan(2L * 1024 * 1024 * 1024));
            }
        }
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new
        {
            Requirement = "DBR-092,DBR-097", Rows = bars.Length, Replays = 3, Seconds = elapsed,
            CpuSeconds = cpu, SampledResidentPeaks = residentPeaks, SampledManagedPeaks = managedPeaks,
            SamplingMilliseconds = 10, NativeTelemetryAvailable = nativeTelemetryAvailable, NativeTelemetryErrors = nativeTelemetryErrors.Distinct().ToArray(), RevisionIdentityDrift = 0,
            Framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            OperatingSystem = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            LogicalCpu = Environment.ProcessorCount,
            Limitation = "In-process 10ms sampling can miss shorter peaks; GC residency is not a leak proof or deployed SLA. Native CPU/RSS is unqualified when zero CPU or implausibly small RSS indicates virtualized process telemetry."
        }));
    }

    [TestCase(false)]
    [TestCase(true)]
    [Property("Requirement", "DBR-095")]
    public async Task ReadAsync_SteadyStateAndColdOwnerStorm_RecordsSeparateLatencyDistributionsAsync(bool coldOwnerStorm)
    {
        // Arrange
        await using var database = await CreateDatabaseAsync();
        // Production DI registers one initialized IMarketBarRepository singleton.
        var owner = Repository(database);
        await owner.UpsertAsync([Bar(0)], CancellationToken.None);
        var reads = new ConcurrentBag<double>();
        var writes = new ConcurrentBag<double>();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 10).Select(worker => Task.Run(async () =>
        {
            await start.Task;
            for (var cycle = 0; cycle < 50; cycle++)
            {
                var repository = coldOwnerStorm ? Repository(database) : owner;
                var watch = Stopwatch.StartNew();
                if (worker < 8)
                {
                    Assert.That(await repository.ReadAsync("MEASURE", DateTimeOffset.MinValue,
                        DateTimeOffset.MaxValue, 1000, CancellationToken.None), Is.Not.Empty);
                    reads.Add(watch.Elapsed.TotalMilliseconds);
                }
                else
                {
                    await repository.UpsertAsync([Bar(1 + (worker - 8) * 50 + cycle)], CancellationToken.None);
                    writes.Add(watch.Elapsed.TotalMilliseconds);
                }
                await Task.Yield();
            }
        })).ToArray();

        // Act: all workers are released by the same barrier, using independent real SQLite connections.
        start.SetResult();
        await Task.WhenAll(tasks);

        // Assert
        Assert.That(reads, Has.Count.EqualTo(400));
        Assert.That(writes, Has.Count.EqualTo(100));
        Assert.That(await Repository(database).ReadAsync("MEASURE", DateTimeOffset.MinValue, DateTimeOffset.MaxValue,
            1000, CancellationToken.None), Has.Count.EqualTo(101));
        Assert.That(await Repository(database).ReadRevisionsAsync("MEASURE", DateTimeOffset.MaxValue, CancellationToken.None), Has.Length.EqualTo(101));
        foreach (var measurements in new[] { reads, writes })
        {
            var ordered = measurements.Order().ToArray();
            TestContext.Out.WriteLine(JsonSerializer.Serialize(new
            {
                Profile = coldOwnerStorm ? "cold-owner-storm-observation-only" : "production-singleton-steady-state",
                ReadP95BudgetApplied = !coldOwnerStorm,
                Operation = measurements == reads ? "read" : "write", Samples = ordered.Length,
                P50Milliseconds = Percentile(ordered, .50), P95Milliseconds = Percentile(ordered, .95),
                P99Milliseconds = Percentile(ordered, .99), MaximumMilliseconds = ordered[^1],
                PercentileMethod = "nearest-rank", LockFailures = 0
            }));
            // Keep the registered sustained-read budget for the production singleton lifecycle.
            // Cold owner creation re-runs migration transactions and remains an unqualified stress profile.
            if (measurements == reads && !coldOwnerStorm)
            {
                Assert.That(Percentile(ordered, .95), Is.LessThan(500));
            }
        }
    }

    private static double? ReadCpuSeconds(Process process, ConcurrentBag<string> errors)
    {
        try
        {
            return process.TotalProcessorTime.TotalSeconds;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            errors.Add("CPU unavailable: " + exception.GetType().Name);
            return null;
        }
    }

    private static long ReadResidentBytes(Process process, ConcurrentBag<string> errors)
    {
        try
        {
            process.Refresh();
            return process.WorkingSet64;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            errors.Add("RSS unavailable: " + exception.GetType().Name);
            return 0;
        }
    }

    private static double Percentile(double[] sorted, double percentile) => sorted[(int)Math.Ceiling(sorted.Length * percentile) - 1];
    private static AdoMarketBarRepository Repository(SqliteTestDatabase database) => new(database.ConnectionString,
        NullLogger<AdoMarketBarRepository>.Instance);
    private static MarketBarInput Bar(int day) => new("MEASURE", new DateTimeOffset(1700, 1, 1, 0, 0, 0, TimeSpan.Zero)
        .AddDays(day), 100, 102, 98, 100, 1000, "Fixture");

    private static async Task<SqliteTestDatabase> CreateDatabaseAsync()
    {
        var database = SqliteTestDatabase.Create(nameof(ResourceMeasurementSupplementTests));
        try
        {
            await using var context = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>()
                .UseSqlite(database.ConnectionString).Options);
            await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }
}
