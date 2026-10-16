using System.Security.Cryptography;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.IntegrationTests;

[TestFixture]
public sealed class SpecialistDatabaseIntegrityTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task InitializeAsync_InvalidHeader_RejectsWithoutChangingFiles(bool legacy)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var options = SpecialistDatabaseOptions.Create(directory);
            var path = legacy ? Path.Combine(directory, "legacy.db") : options.Paths[PersistenceDomain.Macro];
            var original = Enumerable.Repeat((byte)0x42, 4096).ToArray();
            await File.WriteAllBytesAsync(path, original);
            var provider = new SqliteSpecialistPersistenceProvider(options, legacy ? $"Data Source={path}" : null);

            var exception = Assert.ThrowsAsync<InvalidDataException>(() => provider.InitializeAsync(CancellationToken.None));

            Assert.That(exception!.InnerException, Is.TypeOf<SqliteException>());
            Assert.That(exception.Message, Does.Contain(legacy ? "Legacy" : "Macro"));
            Assert.That(await File.ReadAllBytesAsync(path), Is.EqualTo(original));
            Assert.That(Directory.GetFiles(directory), Is.EquivalentTo(new[] { path }));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Test]
    public async Task VerifyExistingAsync_HealthyDatabase_DoesNotChangeBytes()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db");
        var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        try
        {
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE evidence(value TEXT); INSERT INTO evidence VALUES('original')";
                await command.ExecuteNonQueryAsync();
            }
            var original = await File.ReadAllBytesAsync(path);

            await SqliteDatabaseIntegrity.VerifyExistingAsync(connectionString, "Healthy", CancellationToken.None);

            Assert.That(await File.ReadAllBytesAsync(path), Is.EqualTo(original));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task VerifyExistingAsync_MissingDatabase_DoesNotCreateFile()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db");

        await SqliteDatabaseIntegrity.VerifyExistingAsync($"Data Source={path}", "Absent", CancellationToken.None);

        Assert.That(File.Exists(path), Is.False);
    }

    [Test]
    public void InitializeAsync_Cancelled_DoesNotCreateDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var provider = new SqliteSpecialistPersistenceProvider(SpecialistDatabaseOptions.Create(directory));

        Assert.ThrowsAsync<OperationCanceledException>(() => provider.InitializeAsync(new CancellationToken(true)));

        Assert.That(Directory.Exists(directory), Is.False);
    }

    [TestCase(PersistenceDomain.Macro)]
    [TestCase(PersistenceDomain.News)]
    [TestCase(PersistenceDomain.Risk)]
    public async Task InitializeAsync_CorruptUnusedIndex_RejectsBeforeAnyDatabaseChanges(PersistenceDomain domain)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var options = SpecialistDatabaseOptions.Create(directory);
            var path = options.Paths[domain];
            long indexPage;
            long pageSize;
            await using (var connection = new SqliteConnection(options.Connection(domain)))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE evidence(id INTEGER PRIMARY KEY, value TEXT); CREATE INDEX evidence_value ON evidence(value); INSERT INTO evidence VALUES(1, 'retained');";
                await command.ExecuteNonQueryAsync();
                command.CommandText = "SELECT rootpage FROM sqlite_schema WHERE name = 'evidence_value'";
                indexPage = Convert.ToInt64(await command.ExecuteScalarAsync());
                command.CommandText = "PRAGMA page_size";
                pageSize = Convert.ToInt64(await command.ExecuteScalarAsync());
            }
            // Damage only an unrelated index: normal migrations need not read this page.
            await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write))
            {
                stream.Position = (indexPage - 1) * pageSize;
                stream.WriteByte(0);
            }
            var before = SHA256.HashData(await File.ReadAllBytesAsync(path));
            var provider = new SqliteSpecialistPersistenceProvider(options);

            var exception = Assert.ThrowsAsync<InvalidDataException>(() => provider.InitializeAsync(CancellationToken.None));

            Assert.That(exception!.Message, Does.Contain(domain.ToString()).And.Contain("integrity"));
            Assert.That(SHA256.HashData(await File.ReadAllBytesAsync(path)), Is.EqualTo(before));
            Assert.That(Directory.GetFiles(directory), Is.EquivalentTo(new[] { path }));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
