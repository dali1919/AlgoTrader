using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class ExactNativeSourceResolutionTests
{
    [Test]
    public async Task GetMacroAsync_CorrectedSeries_ResolvesFrozenVersionAndRejectsMissingOrCorruptSource()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ExactNativeSourceResolutionTests));
        var store = new SqliteMacroSourceStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        await store.SaveAsync("GDP", new(2024, 1, 1), 100, new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), "ALFRED-vintage", CancellationToken.None);
        var original = (await store.ReadVintagesAsync("GDP", DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None)).Single();
        await store.SaveAsync("GDP", new(2024, 1, 1), 101, new(2025, 2, 1, 0, 0, 0, TimeSpan.Zero), "ALFRED-vintage", CancellationToken.None);
        var reader = new SqliteNativeSourceVersionReader(database.ConnectionString);

        var exact = await reader.GetMacroAsync(original.VersionId, CancellationToken.None);

        Assert.That(exact.Value, Is.EqualTo(100));
        Assert.That(exact.VersionId, Is.EqualTo(original.VersionId));
        Assert.ThrowsAsync<KeyNotFoundException>(() => reader.GetMacroAsync("missing", CancellationToken.None));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "DROP TRIGGER immutable_macro_source_update; UPDATE macro_source_versions SET content_hash='" + new string('B', 64) + "'";
        await command.ExecuteNonQueryAsync();
        Assert.ThrowsAsync<InvalidDataException>(() => reader.GetMacroAsync(original.VersionId, CancellationToken.None));
    }
}
