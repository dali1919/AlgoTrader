using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.IntegrationTests;

public sealed class DataModelMigrationTests
{
    [Test]
    public async Task ApplyAsync_ReplayAndChecksumMismatchPreserveExistingData()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DataModelMigrationTests));
        const string script = "CREATE TABLE fixture(id INTEGER PRIMARY KEY, value TEXT NOT NULL); INSERT INTO fixture VALUES(1,'retained');";

        await SqliteDataModelMigration.ApplyAsync(database.ConnectionString, "fixture", 1, script, CancellationToken.None);
        await SqliteDataModelMigration.ApplyAsync(database.ConnectionString, "fixture", 1, script, CancellationToken.None);
        Assert.ThrowsAsync<InvalidOperationException>(() => SqliteDataModelMigration.ApplyAsync(
            database.ConnectionString, "fixture", 1, "DROP TABLE fixture;", CancellationToken.None));

        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT value FROM fixture WHERE id=1;";
        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo("retained"));
        command.CommandText = "SELECT COUNT(*) FROM data_model_migrations;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(1));
    }

    [Test]
    public async Task ApplyAsync_FailedScriptRollsBackSchemaAndLedgerThenAllowsRetry()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DataModelMigrationTests));

        Assert.ThrowsAsync<SqliteException>(() => SqliteDataModelMigration.ApplyAsync(database.ConnectionString,
            "fixture", 1, "CREATE TABLE fixture(id INTEGER); INSERT INTO nonexistent VALUES(1);", CancellationToken.None));
        await using (var db = await database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name IN ('fixture','data_model_migrations');";
            Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.Zero);
        }

        await SqliteDataModelMigration.ApplyAsync(database.ConnectionString, "fixture", 1,
            "CREATE TABLE fixture(id INTEGER);", CancellationToken.None);
    }

    [Test]
    public void ApplyAsync_InvalidMigrationIdentityRejectsBeforeOpeningDatabase()
    {
        Assert.ThrowsAsync<ArgumentException>(() => SqliteDataModelMigration.ApplyAsync("invalid", "", 1, "SELECT 1;", CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => SqliteDataModelMigration.ApplyAsync("invalid", "fixture", 1, "", CancellationToken.None));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => SqliteDataModelMigration.ApplyAsync("invalid", "fixture", 0, "SELECT 1;", CancellationToken.None));
    }
}
