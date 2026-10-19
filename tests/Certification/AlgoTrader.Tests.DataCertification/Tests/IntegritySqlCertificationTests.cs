using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class IntegritySqlCertificationTests
{
    private static readonly DateTimeOffset Session = new(2008, 9, 15, 20, 0, 0, TimeSpan.Zero);

    [TestCase("SPY")]
    [TestCase("QQQ")]
    [TestCase("EWJ")]
    [Property("CertificationCase", "L2-SQL-001")]
    public async Task AuditAsync_CorrectionReplayAndReversion_RetainsOneCanonicalRowAndThreeOrderedRevisions(string symbol)
    {
        // Arrange
        await using var database = await CreateMarketDatabaseAsync();
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var original = Bar(symbol);
        var correction = original with { AdjustedClose = 49 };

        // Act
        await repository.UpsertAsync([original], CancellationToken.None);
        await repository.UpsertAsync([correction], CancellationToken.None);
        var replay = await repository.UpsertWithResultAsync([correction], CancellationToken.None);
        await repository.UpsertAsync([original], CancellationToken.None);

        // Assert: query physical tables without the repository's readers or selectors.
        await using var connection = await database.OpenConnectionAsync();
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM MarketBars"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM market_bar_revisions"), Is.EqualTo(3));
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM (SELECT Symbol,TimestampUtc FROM MarketBars GROUP BY Symbol,TimestampUtc HAVING COUNT(*)>1)"), Is.Zero);
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM MarketBars WHERE Close=100 AND AdjustedClose=50"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM MarketBars WHERE High<MAX(Open,Close) OR Low>MIN(Open,Close) OR Low<=0 OR Volume<0"), Is.Zero);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT json_extract(payload_json,'$.AdjustedClose') FROM market_bar_revisions ORDER BY sequence";
        await using (var reader = await command.ExecuteReaderAsync())
        {
            var values = new List<double>();
            while (await reader.ReadAsync())
            {
                values.Add(reader.GetDouble(0));
            }
            Assert.That(values, Is.EqualTo(new[] { 50d, 49d, 50d }));
        }
        Assert.That(replay.Unchanged, Is.EqualTo(1));
        Assert.That(replay.Affected, Is.Zero);
        await AssertPhysicalIntegrityAsync(connection);
    }

    [Test]
    [Property("CertificationCase", "L2-SQL-002")]
    public async Task UpsertAsync_SecondJournalInsertFails_DirectSqlFindsNoPartialCanonicalOrRevisionRows()
    {
        // Arrange
        await using var database = await CreateMarketDatabaseAsync();
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        await repository.UpsertAsync([Bar("SPY")], CancellationToken.None);
        await using var connection = await database.OpenConnectionAsync();
        await ExecuteAsync(connection, "CREATE TRIGGER lot2_abort BEFORE INSERT ON market_bar_revisions WHEN NEW.symbol='EWJ' BEGIN SELECT RAISE(ABORT,'Injected second append failure'); END");

        // Act
        Assert.ThrowsAsync<SqliteException>(() => repository.UpsertAsync([Bar("QQQ"), Bar("EWJ")], CancellationToken.None));

        // Assert
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM MarketBars"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM market_bar_revisions"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM MarketBars WHERE Symbol<>'SPY'"), Is.Zero);
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM market_bar_revisions WHERE symbol<>'SPY'"), Is.Zero);
        await AssertPhysicalIntegrityAsync(connection);
    }

    [TestCase("UPDATE market_bar_revisions SET data_hash='tampered'")]
    [TestCase("UPDATE market_bar_revisions SET captured_ticks=0")]
    [Property("CertificationCase", "L2-SQL-003")]
    public async Task ExecuteAsync_RevisionMutation_IsRejectedByDatabaseGuard(string mutation)
    {
        // Arrange
        await using var database = await CreateMarketDatabaseAsync();
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        await repository.UpsertAsync([Bar("SPY")], CancellationToken.None);
        await using var connection = await database.OpenConnectionAsync();

        // Act / Assert
        Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(connection, mutation));
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM market_bar_revisions WHERE length(data_hash)=64 AND captured_ticks>0"), Is.EqualTo(1));
        await AssertPhysicalIntegrityAsync(connection);
    }

    [TestCase("High=1")]
    [TestCase("Low=101")]
    [TestCase("Volume=-1")]
    [Property("CertificationCase", "L2-SQL-004")]
    public async Task AuditAsync_BypassedRepositoryValidation_DetectsInvalidPhysicalPrice(string mutation)
    {
        // Arrange: intentional fixture damage proves the independent oracle is sensitive.
        await using var database = await CreateMarketDatabaseAsync();
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        await repository.UpsertAsync([Bar("SPY")], CancellationToken.None);
        await using var connection = await database.OpenConnectionAsync();

        // Act
        await ExecuteAsync(connection, "UPDATE MarketBars SET " + mutation);

        // Assert: structural integrity alone cannot establish financial validity.
        await AssertPhysicalIntegrityAsync(connection);
        Assert.That(await ScalarAsync(connection, "SELECT COUNT(*) FROM MarketBars WHERE High<MAX(Open,Close) OR Low>MIN(Open,Close) OR Low<=0 OR Volume<0"), Is.EqualTo(1));
    }

    [TestCase(PersistenceDomain.Equity)]
    [TestCase(PersistenceDomain.Macro)]
    [TestCase(PersistenceDomain.News)]
    [TestCase(PersistenceDomain.Risk)]
    [Property("CertificationCase", "L2-BACKUP-001")]
    public async Task BackupDatabase_CommittedAndPendingWrites_RestoreRetainsOnlyCommittedSnapshot(PersistenceDomain domain)
    {
        // Arrange: technical SQLite snapshot test; this is not an operational RPO/RTO qualification.
        var directory = Path.Combine(Path.GetTempPath(), "AlgoTrader.Certification.Backup", Guid.NewGuid().ToString("N"));
        var options = SpecialistDatabaseOptions.Create(directory);
        try
        {
            await new SqliteSpecialistPersistenceProvider(options).InitializeAsync(CancellationToken.None);
            await using var source = new SqliteConnection(options.Connection(domain));
            await source.OpenAsync();
            await ExecuteAsync(source, "PRAGMA journal_mode=WAL; CREATE TABLE lot2_backup_probe(id INTEGER PRIMARY KEY, value TEXT NOT NULL); INSERT INTO lot2_backup_probe VALUES(1,'committed')");
            await using var writer = new SqliteConnection(options.Connection(domain));
            await writer.OpenAsync();
            await using var pending = writer.BeginTransaction();
            await using (var insert = writer.CreateCommand())
            {
                insert.Transaction = pending;
                insert.CommandText = "INSERT INTO lot2_backup_probe VALUES(2,'uncommitted')";
                await insert.ExecuteNonQueryAsync();
            }
            var restoredPath = Path.Combine(directory, "restored.db");

            // Act: a separate read connection sees the committed WAL snapshot.
            await using (var destination = new SqliteConnection($"Data Source={restoredPath};Pooling=False"))
            {
                await destination.OpenAsync();
                source.BackupDatabase(destination);
            }
            await pending.RollbackAsync();

            // Assert: reopen independently and inspect SQL, including the migration ledger.
            await using var restored = new SqliteConnection($"Data Source={restoredPath};Pooling=False");
            await restored.OpenAsync();
            Assert.That(await ScalarAsync(restored, "SELECT COUNT(*) FROM lot2_backup_probe WHERE id=1 AND value='committed'"), Is.EqualTo(1));
            Assert.That(await ScalarAsync(restored, "SELECT COUNT(*) FROM lot2_backup_probe"), Is.EqualTo(1));
            Assert.That(await ScalarAsync(restored, "SELECT COUNT(*) FROM data_model_migrations"),
                Is.EqualTo(await ScalarAsync(source, "SELECT COUNT(*) FROM data_model_migrations")));
            await AssertPhysicalIntegrityAsync(restored);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    private static async Task<SqliteTestDatabase> CreateMarketDatabaseAsync()
    {
        var database = SqliteTestDatabase.Create(nameof(IntegritySqlCertificationTests));
        var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options;
        await using var context = new TradingDbContext(options);
        await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
        return database;
    }

    private static MarketBarInput Bar(string symbol) => new(symbol, Session, 100, 102, 98, 100, 1000, "Primary",
        AdjustedClose: 50, AdjustedCloseBasis: "SplitAndDividendAdjusted");

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task AssertPhysicalIntegrityAsync(SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check";
        await using (var reader = await command.ExecuteReaderAsync())
        {
            var messages = new List<string>();
            while (await reader.ReadAsync())
            {
                messages.Add(reader.GetString(0));
            }
            Assert.That(messages, Is.EqualTo(new[] { "ok" }));
        }
        command.CommandText = "PRAGMA foreign_key_check";
        await using var violations = await command.ExecuteReaderAsync();
        Assert.That(await violations.ReadAsync(), Is.False);
    }
}
