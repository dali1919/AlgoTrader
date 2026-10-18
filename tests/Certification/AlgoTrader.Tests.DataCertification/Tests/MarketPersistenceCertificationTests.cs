using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class MarketPersistenceCertificationTests
{
    private SqliteTestDatabase? _database;
    private static readonly DateTimeOffset Session = new(2008, 9, 15, 20, 0, 0, TimeSpan.Zero);
    private SqliteTestDatabase Database => _database ?? throw new InvalidOperationException("Fixture is not initialized.");

    [SetUp]
    public async Task SetUpAsync()
    {
        _database = SqliteTestDatabase.Create(nameof(MarketPersistenceCertificationTests));
        var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(Database.ConnectionString).Options;
        await using var context = new TradingDbContext(options);
        await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    [TestCase("SPY", 1993, 1, 29)]
    [TestCase("QQQ", 2000, 3, 10)]
    [TestCase("EWJ", 2008, 9, 15)]
    [Property("CertificationCase", "LC-STORE-001")]
    public async Task UpsertAsync_OldMultiAssetSession_RestartPreservesRawAndAdjustedPrices(string symbol, int year, int month, int day)
    {
        // Arrange
        var row = Bar() with { Symbol = symbol, TimestampUtc = new DateTimeOffset(year, month, day, 20, 0, 0, TimeSpan.Zero) };

        // Act
        var result = await Repository().UpsertWithResultAsync([row], CancellationToken.None);
        var read = (await Repository().ReadAsync(symbol, row.TimestampUtc, row.TimestampUtc, 10, CancellationToken.None)).Single();

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(result.Inserted, Is.EqualTo(1));
            Assert.That(result.Updated, Is.Zero);
            Assert.That(read, Is.EqualTo(row));
            Assert.That(read.Close, Is.EqualTo(100));
            Assert.That(read.AdjustedClose, Is.EqualTo(50));
        });
    }

    [Test]
    [Property("CertificationCase", "LC-REPLAY-001")]
    public async Task UpsertAsync_ExactReplay_DoesNotDuplicateRowsOrRevisions()
    {
        // Arrange
        await Repository().UpsertAsync([Bar()], CancellationToken.None);

        // Act
        var replay = await Repository().UpsertWithResultAsync([Bar()], CancellationToken.None);
        var revisions = await Repository().ReadRevisionsAsync("SPY", DateTimeOffset.MaxValue, CancellationToken.None);
        var rows = await Repository().ReadAsync("SPY", Session, Session, 10, CancellationToken.None);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(replay.Inserted, Is.Zero);
            Assert.That(replay.Updated, Is.Zero);
            Assert.That(replay.Unchanged, Is.EqualTo(1));
            Assert.That(replay.Affected, Is.Zero);
            Assert.That(revisions, Has.Length.EqualTo(1));
            Assert.That(rows, Has.Count.EqualTo(1));
        });
    }

    [Test]
    [Property("CertificationCase", "LC-REPLAY-002")]
    public async Task UpsertAsync_AdjustmentCorrection_PreservesOriginalRevisionAndRawClose()
    {
        // Arrange
        await Repository().UpsertAsync([Bar()], CancellationToken.None);

        // Act
        var result = await Repository().UpsertWithResultAsync([Bar() with { AdjustedClose = 49 }], CancellationToken.None);
        var revisions = await Repository().ReadRevisionsAsync("SPY", DateTimeOffset.MaxValue, CancellationToken.None);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(result.Updated, Is.EqualTo(1));
            Assert.That(result.Inserted, Is.Zero);
            Assert.That(revisions.Select(row => row.Bar.AdjustedClose), Is.EqualTo(new double?[] { 50, 49 }));
            Assert.That(revisions.Select(row => row.Bar.Close), Is.All.EqualTo(100));
            Assert.That(revisions.Select(row => row.Id).Distinct().Count(), Is.EqualTo(2));
        });
    }

    [Test]
    [Property("CertificationCase", "LC-PIT-006")]
    public async Task ReadNativeObservationsAsync_HistoricalBackfill_StrictModeExcludesLateCapture()
    {
        // Arrange
        await Repository().UpsertAsync([Bar()], CancellationToken.None);
        var historicalCutoff = Session.AddDays(1);

        // Act
        var strict = await Repository().ReadNativeObservationsAsync("SPY", Session, historicalCutoff,
            "StrictObservedAsOf", CancellationToken.None);
        var reconstruction = await Repository().ReadNativeObservationsAsync("SPY", Session, historicalCutoff,
            "HistoricalReconstruction", CancellationToken.None);

        // Assert
        Assert.That(strict, Is.Empty);
        Assert.That(reconstruction, Has.Length.EqualTo(1));
        Assert.That(reconstruction.Single().RecordedAtUtc, Is.GreaterThan(historicalCutoff));
    }

    [TestCase(0, "SplitAdjusted")]
    [TestCase(-1, "SplitAdjusted")]
    [TestCase(double.NaN, "SplitAdjusted")]
    [TestCase(double.PositiveInfinity, "SplitAdjusted")]
    [TestCase(50, null)]
    [TestCase(null, "SplitAdjusted")]
    [TestCase(50, "Raw")]
    [Property("CertificationCase", "LC-PRICE-003")]
    public async Task UpsertAsync_InvalidAdjustedPrice_RejectsBatchWithoutPartialWrite(double? adjusted, string? basis)
    {
        // Arrange
        var valid = Bar() with { Symbol = "QQQ" };
        var invalid = Bar() with { AdjustedClose = adjusted, AdjustedCloseBasis = basis };

        // Act / Assert
        Assert.ThrowsAsync<ArgumentException>(() => Repository().UpsertAsync([valid, invalid], CancellationToken.None));
        Assert.That(await Repository().ReadAsync("QQQ", Session, Session, 10, CancellationToken.None), Is.Empty);
        Assert.That(await Repository().ReadRevisionsAsync("QQQ", DateTimeOffset.MaxValue, CancellationToken.None), Is.Empty);
    }

    [Test]
    [Property("CertificationCase", "LC-STORE-002")]
    public async Task UpsertAsync_DatabaseFailure_RollsBackCanonicalRowsAndRevisionJournal()
    {
        // Arrange
        await Repository().UpsertAsync([Bar()], CancellationToken.None);
        await ExecuteAsync("CREATE TRIGGER certification_abort BEFORE UPDATE ON MarketBars BEGIN SELECT RAISE(ABORT, 'Injected certification failure'); END;");

        // Act / Assert
        Assert.ThrowsAsync<SqliteException>(() => Repository().UpsertAsync(
            [Bar() with { Symbol = "QQQ" }, Bar() with { AdjustedClose = 49 }], CancellationToken.None));
        Assert.That(await Repository().ReadAsync("QQQ", Session, Session, 10, CancellationToken.None), Is.Empty);
        Assert.That(await Repository().ReadRevisionsAsync("QQQ", DateTimeOffset.MaxValue, CancellationToken.None), Is.Empty);
        var spy = (await Repository().ReadAsync("SPY", Session, Session, 10, CancellationToken.None)).Single();
        Assert.That(spy.AdjustedClose, Is.EqualTo(50));
        Assert.That(await Repository().ReadRevisionsAsync("SPY", DateTimeOffset.MaxValue, CancellationToken.None), Has.Length.EqualTo(1));
    }

    [Test]
    [Property("CertificationCase", "LC-REPLAY-003")]
    public async Task UpsertAsync_ConflictingBatch_IsRejectedBeforeCanonicalOrRevisionWrite()
    {
        // Arrange
        var original = Bar();
        var conflict = original with { Close = 101 };

        // Act / Assert
        Assert.ThrowsAsync<ArgumentException>(() => Repository().UpsertAsync([original, conflict], CancellationToken.None));
        Assert.That(await Repository().ReadAsync("SPY", Session, Session, 10, CancellationToken.None), Is.Empty);
        Assert.That(await Repository().ReadRevisionsAsync("SPY", DateTimeOffset.MaxValue, CancellationToken.None), Is.Empty);
    }

    [Test]
    [Property("CertificationCase", "LC-STORE-003")]
    public async Task ReadRevisionsAsync_TamperedPayload_RejectsChecksumMismatch()
    {
        // Arrange
        await Repository().UpsertAsync([Bar()], CancellationToken.None);
        await ExecuteAsync("DROP TRIGGER immutable_market_revision; UPDATE market_bar_revisions SET payload_json=json_set(payload_json,'$.AdjustedClose',49);");

        // Act / Assert
        Assert.ThrowsAsync<InvalidDataException>(() => Repository().ReadRevisionsAsync("SPY", DateTimeOffset.MaxValue, CancellationToken.None));
    }

    private AdoMarketBarRepository Repository() => new(Database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static MarketBarInput Bar() => new("SPY", Session, 100, 102, 98, 100, 1000, "Primary",
        AdjustedClose: 50, AdjustedCloseBasis: "SplitAndDividendAdjusted");
}
