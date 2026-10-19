using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("QuantSupplement")]
[Category("Offline")]
public sealed class SqliteConcurrencyConfigurationSupplementTests
{
    [TestCase(false)]
    [TestCase(true)]
    [Property("Requirement", "DBR-095")]
    public async Task InitializeAsync_LegacyAndSpecialistRiskFiles_EnableWalWithoutReducingDurabilityAsync(bool specialist)
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(SqliteConcurrencyConfigurationSupplementTests));
        var connectionString = database.ConnectionString;

        // Act: exercise the actual production entry points, not a test-only PRAGMA setup.
        if (specialist)
        {
            var options = SpecialistDatabaseOptions.Create(Path.Combine(Path.GetDirectoryName(database.DatabasePath)
                ?? throw new InvalidOperationException("Missing test directory."), Path.GetFileNameWithoutExtension(database.DatabasePath)));
            var provider = new SqliteSpecialistPersistenceProvider(options);
            await provider.InitializeAsync(CancellationToken.None);
            connectionString = options.Connection(PersistenceDomain.Risk);
        }
        else
        {
            await using var context = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>()
                .UseSqlite(connectionString).Options);
            await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
        }

        // Assert
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo("wal"));
        command.CommandText = "PRAGMA synchronous;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(2), "FULL durability must remain enabled.");
        command.CommandText = "PRAGMA integrity_check;";
        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo("ok"));
    }
}
