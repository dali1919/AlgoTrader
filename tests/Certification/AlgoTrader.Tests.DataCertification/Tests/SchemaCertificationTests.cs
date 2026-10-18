using System.Text.Json;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class SchemaCertificationTests
{
    [Test]
    [Property("CertificationCase", "LC-SCHEMA-001")]
    public async Task InitializeAsync_IsolatedSpecialistDatabases_ProduceStableSchemasAndMigrationLedgers()
    {
        // Arrange
        var directory = Path.Combine(Path.GetTempPath(), "AlgoTrader.Certification.Schema", Guid.NewGuid().ToString("N"));
        var options = SpecialistDatabaseOptions.Create(directory);
        var provider = new SqliteSpecialistPersistenceProvider(options);
        try
        {
            // Act
            await provider.InitializeAsync(CancellationToken.None);
            var first = await ReadSchemasAsync(options);
            await provider.InitializeAsync(CancellationToken.None);
            var restarted = await ReadSchemasAsync(options);

            // Assert
            Assert.That(restarted, Is.EqualTo(first));
            Assert.That(options.Paths.Values.Distinct().Count(), Is.EqualTo(4));
            using var schema = JsonDocument.Parse(first);
            foreach (var domain in Enum.GetValues<PersistenceDomain>())
            {
                var entry = schema.RootElement.GetProperty(domain.ToString());
                Assert.That(entry.GetProperty("integrity").GetString(), Is.EqualTo("ok"));
                Assert.That(entry.GetProperty("foreignKeyViolations").GetInt32(), Is.Zero);
                Assert.That(entry.GetProperty("migrations").GetArrayLength(), Is.GreaterThan(0));
            }

            var output = Path.Combine(TestContext.CurrentContext.WorkDirectory, "TestResults", "DataCertification");
            Directory.CreateDirectory(output);
            var path = Path.Combine(output, "schema-baseline.json");
            await File.WriteAllTextAsync(path, first);
            TestContext.AddTestAttachment(path, "Observed specialist schema and checksummed migration baseline");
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

    private static async Task<string> ReadSchemasAsync(SpecialistDatabaseOptions options)
    {
        var domains = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            await using var connection = new SqliteConnection(options.Connection(domain));
            await connection.OpenAsync();
            var objects = await ReadRowsAsync(connection,
                "SELECT type,name,tbl_name,sql FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' AND sql IS NOT NULL ORDER BY type,name");
            var migrations = await ReadRowsAsync(connection,
                "SELECT component,version,checksum FROM data_model_migrations ORDER BY component,version");
            var violations = await ReadRowsAsync(connection, "PRAGMA foreign_key_check");
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA integrity_check";
            domains.Add(domain.ToString(), new
            {
                integrity = Convert.ToString(await command.ExecuteScalarAsync()),
                foreignKeyViolations = violations.Count,
                objects,
                migrations
            });
        }

        return JsonSerializer.Serialize(domains, new JsonSerializerOptions { WriteIndented = true });
    }

    private static async Task<List<Dictionary<string, object?>>> ReadRowsAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<Dictionary<string, object?>>();
        while (await reader.ReadAsync())
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                row.Add(reader.GetName(index), reader.IsDBNull(index) ? null : reader.GetValue(index));
            }
            rows.Add(row);
        }
        return rows;
    }
}
