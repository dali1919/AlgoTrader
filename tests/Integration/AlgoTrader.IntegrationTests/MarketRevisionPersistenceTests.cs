using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.IntegrationTests;

public sealed class MarketRevisionPersistenceTests
{
    private SqliteTestDatabase _database = null!;
    private AdoMarketBarRepository _repository = null!;
    private static readonly DateTimeOffset At = new(2025, 1, 1, 23, 0, 0, TimeSpan.Zero);

    [SetUp]
    public async Task SetUpAsync()
    {
        _database = SqliteTestDatabase.Create(nameof(MarketRevisionPersistenceTests));
        await using var db = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(_database.ConnectionString).Options);
        await DatabaseBootstrap.InitializeAsync(db, CancellationToken.None);
        _repository = new AdoMarketBarRepository(_database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
    }

    [TearDown]
    public async Task TearDownAsync() => await _database.DisposeAsync();

    [Test]
    public async Task UpsertAsync_CorrectionReplayAndReversionPreserveChronologicalObservations()
    {
        var original = Bar(100);
        await _repository.UpsertAsync([original], CancellationToken.None);
        var first = (await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None)).Single();

        await _repository.UpsertAsync([Bar(101)], CancellationToken.None);
        await _repository.UpsertAsync([Bar(101)], CancellationToken.None);
        await _repository.UpsertAsync([original], CancellationToken.None);
        var revisions = await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None);
        var oldWindow = await _repository.ReadRevisionsAsync("A", first.CapturedAt, CancellationToken.None);
        var before = await _repository.ReadRevisionsAsync("A", first.CapturedAt.AddTicks(-1), CancellationToken.None);

        Assert.That(revisions.Select(item => item.Bar.Close), Is.EqualTo(new[] { 100d, 101d, 100d }));
        Assert.That(revisions.Select(item => item.Id).Distinct().Count(), Is.EqualTo(3));
        Assert.That(oldWindow, Has.Length.EqualTo(1));
        Assert.That(before, Is.Empty);
    }

    [Test]
    public async Task InsertMissingAsync_PreservesProviderDisagreementWhileKeepingCanonicalPriority()
    {
        await _repository.InsertMissingAsync([Bar(100)], CancellationToken.None);

        await _repository.InsertMissingAsync([Bar(102) with { Provider = "Backup" }], CancellationToken.None);
        var canonical = await _repository.ReadAsync("A", At.AddDays(-1), At.AddDays(1), 10, CancellationToken.None);
        var observations = await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.That(canonical.Single().Close, Is.EqualTo(100));
        Assert.That(observations, Has.Length.EqualTo(2));
        Assert.That(observations.Select(item => item.Bar.Provider), Is.EqualTo(new[] { "Provider", "Backup" }));
    }

    [Test]
    public async Task UpsertAsync_ContradictorySameKeyBatchRejectsBeforeAnyWrite()
    {
        Assert.ThrowsAsync<ArgumentException>(() => _repository.UpsertAsync([Bar(100), Bar(101)], CancellationToken.None));

        Assert.That(await _repository.ReadAsync("A", At.AddDays(-1), At.AddDays(1), 10, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task UpsertAsync_CanonicalWriteFailureRollsBackRevisionAndClearPurgesBothStores()
    {
        await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None);
        await using (var db = await _database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TRIGGER reject_canonical_bar BEFORE INSERT ON MarketBars
                BEGIN SELECT RAISE(ABORT, 'Injected canonical write failure'); END;
                """;
            await command.ExecuteNonQueryAsync();
        }

        Assert.ThrowsAsync<SqliteException>(() => _repository.UpsertAsync([Bar(100)], CancellationToken.None));
        Assert.That(await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None), Is.Empty);
        await using (var db = await _database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "DROP TRIGGER reject_canonical_bar;";
            await command.ExecuteNonQueryAsync();
        }

        await _repository.UpsertAsync([Bar(100)], CancellationToken.None);
        Assert.That(await _repository.DeleteAllAsync(CancellationToken.None), Is.EqualTo(1));
        Assert.That(await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task ReadRevisionsAsync_InvalidWindowAndTamperedDataRejectsUnreliableEvidence()
    {
        Assert.ThrowsAsync<ArgumentException>(() => _repository.ReadRevisionsAsync("", DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => _repository.ReadRevisionsAsync("A", At, CancellationToken.None, At.AddDays(1)));
        await _repository.UpsertAsync([Bar(100)], CancellationToken.None);
        await using (var db = await _database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = """
                DROP TRIGGER immutable_market_revision;
                UPDATE market_bar_revisions SET data_hash='tampered';
                """;
            await command.ExecuteNonQueryAsync();
        }

        Assert.ThrowsAsync<InvalidDataException>(() => _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None));
    }

    private static MarketBarInput Bar(double close) => new("A", At, close, close, close, close, 1000, "Provider");
}
