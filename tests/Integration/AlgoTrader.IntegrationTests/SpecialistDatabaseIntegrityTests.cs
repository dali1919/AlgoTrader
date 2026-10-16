using System.Security.Cryptography;
using System.Diagnostics;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.IntegrationTests;

[TestFixture]
public sealed class SpecialistDatabaseIntegrityTests
{
    [TestCase(PersistenceDomain.Macro)]
    [TestCase(PersistenceDomain.News)]
    [TestCase(PersistenceDomain.Risk)]
    public async Task InitializeAsync_HotRollbackJournal_RecoversCommittedStateBeforeIntegrityCheck(PersistenceDomain domain)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Process? child = null;
        try
        {
            var options = SpecialistDatabaseOptions.Create(directory);
            await new SqliteSpecialistPersistenceProvider(options).InitializeAsync(CancellationToken.None);
            await using (var connection = new SqliteConnection(options.Connection(domain)))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE recovery_evidence(id INTEGER PRIMARY KEY, value BLOB); WITH RECURSIVE n(i) AS (VALUES(1) UNION ALL SELECT i+1 FROM n WHERE i<200) INSERT INTO recovery_evidence SELECT i,zeroblob(4096) FROM n;";
                await command.ExecuteNonQueryAsync();
            }
            var signal = Path.Combine(directory, "transaction-ready");
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            foreach (var argument in new[] { "exec", "--runtimeconfig", Path.ChangeExtension(typeof(SpecialistDatabaseIntegrityTests).Assembly.Location, ".runtimeconfig.json"),
                typeof(SqliteCrashWorker).Assembly.Location, options.Paths[domain], signal })
            {
                start.ArgumentList.Add(argument);
            }
            child = Process.Start(start) ?? throw new InvalidOperationException("Crash worker did not start.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (!File.Exists(signal))
            {
                if (child.HasExited)
                {
                    Assert.Fail("Crash worker exited before holding its transaction: " + await child.StandardError.ReadToEndAsync());
                }
                await Task.Delay(20, timeout.Token);
            }
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync(timeout.Token);
            Assert.That(File.Exists(options.Paths[domain] + "-journal"), Is.True);

            await new SqliteSpecialistPersistenceProvider(options).InitializeAsync(CancellationToken.None);

            await using var recovered = new SqliteConnection(options.Connection(domain));
            await recovered.OpenAsync();
            await using var check = recovered.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM recovery_evidence WHERE value=zeroblob(4096)";
            Assert.That(Convert.ToInt32(await check.ExecuteScalarAsync()), Is.EqualTo(200));
            check.CommandText = "PRAGMA integrity_check";
            Assert.That(await check.ExecuteScalarAsync(), Is.EqualTo("ok"));
        }
        finally
        {
            if (child is not null)
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                    await child.WaitForExitAsync();
                }
                child.Dispose();
            }
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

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
