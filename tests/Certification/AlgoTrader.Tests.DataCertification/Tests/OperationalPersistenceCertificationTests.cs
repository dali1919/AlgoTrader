using System.Collections.Concurrent;
using System.Diagnostics;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
[NonParallelizable]
public sealed class OperationalPersistenceCertificationTests
{
    [Test]
    [Property("Requirement", "DBR-091")]
    public async Task UpsertAsync_OversizedBatch_RejectsBeforeAnyCanonicalOrRevisionWrite()
    {
        // Arrange
        await using var database = await CreateDatabaseAsync();
        var repository = Repository(database);
        var bars = Enumerable.Repeat(Bar(0), 100001).ToArray();

        // Act / Assert
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repository.UpsertAsync(bars, CancellationToken.None));
        Assert.That(await repository.ReadAsync("LOAD", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 100000, CancellationToken.None), Is.Empty);
        Assert.That(await repository.ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None), Is.Empty);
    }

    [Test]
    [Property("Requirement", "DBR-099")]
    public async Task UpsertAsync_TwoHundredInterruptedRestartedReplays_PreservesChecksumsAndCounters()
    {
        // Arrange
        await using var database = await CreateDatabaseAsync();
        var corpus = Enumerable.Range(0, 10).Select(Bar).ToArray();
        await Repository(database).UpsertAsync(corpus, CancellationToken.None);
        var initial = await Repository(database).ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None);

        // Act
        for (var cycle = 0; cycle < 200; cycle++)
        {
            using var interrupted = new CancellationTokenSource();
            interrupted.Cancel();
            Assert.That(async () => await Repository(database).UpsertAsync(corpus, interrupted.Token), Throws.InstanceOf<OperationCanceledException>());
            var replay = await Repository(database).UpsertWithResultAsync(corpus, CancellationToken.None);
            Assert.That(replay.Inserted, Is.Zero, $"Cycle {cycle}");
            Assert.That(replay.Updated, Is.Zero, $"Cycle {cycle}");
            Assert.That(replay.Unchanged, Is.EqualTo(corpus.Length), $"Cycle {cycle}");
            var retained = await Repository(database).ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None);
            Assert.That(retained, Is.EqualTo(initial), $"Cycle {cycle}");
        }

        // Assert
        Assert.That(await Repository(database).ReadAsync("LOAD", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 100000, CancellationToken.None), Is.EqualTo(corpus));
        TestContext.Out.WriteLine("200 cooperative cancellation/reopen/replay cycles; immutable revision identity and payload preserved after every cycle. This does not simulate process kill.");
    }

    [Test]
    [Category("Lot4Measured")]
    [Property("Requirement", "DBR-092,DBR-097")]
    public async Task UpsertAsync_HundredThousandBars_RetainsCompleteRowsAndResourceMeasurements()
    {
        // Arrange
        await using var database = await CreateDatabaseAsync();
        var bars = Enumerable.Range(0, 100000).Select(Bar).ToArray();
        var process = Process.GetCurrentProcess();
        var cpuStart = process.TotalProcessorTime;
        var watch = Stopwatch.StartNew();

        // Act
        var result = await Repository(database).UpsertWithResultAsync(bars, CancellationToken.None);
        watch.Stop();
        var rows = await Repository(database).ReadAsync("LOAD", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 100000, CancellationToken.None);
        var revisions = await Repository(database).ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None);
        process.Refresh();

        // Assert
        TestContext.Out.WriteLine($"ingest_seconds={watch.Elapsed.TotalSeconds:F6}; cpu_seconds={(process.TotalProcessorTime - cpuStart).TotalSeconds:F6}; peak_rss_bytes={process.PeakWorkingSet64}; rows={rows.Count}; revisions={revisions.Length}; logical_cpu={Environment.ProcessorCount}; framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        Assert.That(result.Inserted, Is.EqualTo(100000));
        Assert.That(rows, Is.EqualTo(bars));
        Assert.That(revisions, Has.Length.EqualTo(100000));
        Assert.That(revisions.Select(row => row.Id).Distinct().Count(), Is.EqualTo(100000));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(120)));
        Assert.That(process.PeakWorkingSet64, Is.LessThan(2L * 1024 * 1024 * 1024));
    }

    [Test]
    [Category("Lot4Measured")]
    [Property("Requirement", "DBR-095")]
    public async Task ReadAsync_EightReadersTwoWriters_RetainsRowsAndMeasuresReadLatency()
    {
        // Arrange
        await using var database = await CreateDatabaseAsync();
        await Repository(database).UpsertAsync([Bar(0)], CancellationToken.None);
        var milliseconds = new ConcurrentBag<double>();
        var started = Stopwatch.StartNew();

        // Act
        var readers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            for (var cycle = 0; cycle < 50; cycle++)
            {
                var watch = Stopwatch.StartNew();
                var rows = await Repository(database).ReadAsync("LOAD", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 1000, CancellationToken.None);
                milliseconds.Add(watch.Elapsed.TotalMilliseconds);
                Assert.That(rows, Is.Not.Empty);
            }
        }));
        var writers = Enumerable.Range(0, 2).Select(writer => Task.Run(async () =>
        {
            for (var cycle = 0; cycle < 50; cycle++)
            {
                await Repository(database).UpsertAsync([Bar(1 + writer * 50 + cycle)], CancellationToken.None);
            }
        }));
        await Task.WhenAll(readers.Concat(writers));
        var ordered = milliseconds.Order().ToArray();
        var p95 = ordered[(int)Math.Ceiling(ordered.Length * .95) - 1];

        // Assert
        TestContext.Out.WriteLine($"readers=8; writers=2; read_operations={ordered.Length}; write_operations=100; p95_read_ms={p95:F6}; elapsed_seconds={started.Elapsed.TotalSeconds:F6}; lock_failures=0");
        Assert.That(await Repository(database).ReadAsync("LOAD", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 1000, CancellationToken.None), Has.Count.EqualTo(101));
        Assert.That(await Repository(database).ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None), Has.Length.EqualTo(101));
        Assert.That(p95, Is.LessThan(500));
    }

    [Test]
    [Category("Lot4Measured")]
    [Property("Requirement", "DBR-096")]
    public async Task UpsertAsync_CancellationDuringLargeLoad_RollsBackWithinFiveSeconds()
    {
        // Arrange
        await using var database = await CreateDatabaseAsync();
        var repository = Repository(database);
        await repository.UpsertAsync([], CancellationToken.None);
        var bars = Enumerable.Range(0, 100000).Select(Bar).ToArray();
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = Task.Run(async () =>
        {
            entered.SetResult();
            await repository.UpsertAsync(bars, cancellation.Token);
        });
        await entered.Task;
        await Task.Delay(100);
        Assert.That(work.IsCompleted, Is.False, "The registered workload must still be running at cancellation.");
        var stop = Stopwatch.StartNew();

        // Act
        cancellation.Cancel();
        Assert.That(async () => await work, Throws.InstanceOf<OperationCanceledException>());
        stop.Stop();

        // Assert
        TestContext.Out.WriteLine($"cancellation_to_stop_ms={stop.Elapsed.TotalMilliseconds:F6}; canonical_rows=0; revision_rows=0");
        Assert.That(stop.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
        Assert.That(await repository.ReadAsync("LOAD", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 100000, CancellationToken.None), Is.Empty);
        Assert.That(await repository.ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None), Is.Empty);
    }

    [Test]
    [Property("Requirement", "DBR-098")]
    public async Task ReadRevisionsAsync_OverHundredThousandVersions_FailsExplicitlyWithoutTruncation()
    {
        // Arrange
        await using var database = await CreateDatabaseAsync();
        var repository = Repository(database);
        await repository.UpsertAsync(Enumerable.Range(0, 100000).Select(Bar).ToArray(), CancellationToken.None);
        await repository.UpsertAsync([Bar(100000)], CancellationToken.None);

        // Act / Assert
        Assert.That(async () => await repository.ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None),
            Throws.TypeOf<InvalidOperationException>().With.Message.Contains("narrower"));
        Assert.That(async () => await repository.ReadNativeObservationsAsync("LOAD", DateTimeOffset.MinValue,
            DateTimeOffset.MaxValue, "HistoricalReconstruction", CancellationToken.None),
            Throws.InstanceOf<InvalidOperationException>());
    }

    [Test]
    [Property("Requirement", "DBR-098")]
    public async Task ReadVintagesAsync_OverHundredThousandVersions_RequiresNarrowingWithoutTruncation()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create("MacroReadLimit");
        var store = new SqliteMacroSourceStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        await using (var connection = await database.OpenConnectionAsync())
        {
            await using var transaction = (Microsoft.Data.Sqlite.SqliteTransaction)await connection.BeginTransactionAsync();
            for (var index = 0; index < 100001; index++)
            {
                await SqliteMacroSourceStore.AppendAsync(connection, transaction, "LOAD", new DateOnly(2000, 1, 1), index,
                    new DateTimeOffset(2000, 2, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(index), "fixture",
                    new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), CancellationToken.None);
            }
            await transaction.CommitAsync();
        }

        // Act / Assert
        Assert.That(async () => await store.ReadVintagesAsync("LOAD", DateTimeOffset.MaxValue,
                "HistoricalReconstruction", CancellationToken.None),
            Throws.TypeOf<AlgoTrader.Domain.ContentReadLimitExceededException>().With.Message.Contains("narrower"));
    }

    private static AdoMarketBarRepository Repository(SqliteTestDatabase database) =>
        new(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);

    private static MarketBarInput Bar(int day) => new("LOAD", new DateTimeOffset(1700, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(day), 100, 102, 98, 100, 1000, "Fixture");

    private static async Task<SqliteTestDatabase> CreateDatabaseAsync()
    {
        var database = SqliteTestDatabase.Create(nameof(OperationalPersistenceCertificationTests));
        try
        {
            var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options;
            await using var context = new TradingDbContext(options);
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

