using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.IntegrationTests;

public sealed class MacroRevisionRecoveryAcceptanceTests
{
    private static readonly DateOnly ObservationDate = new(2020, 1, 1);
    private static readonly DateTimeOffset FirstRelease = new(2020, 2, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task GetObservationsAsync_NewRemoteAlfredRevision_IsReconstructedOnlyWhenExplicitAndNeverBackdatesObservation()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(MacroRevisionRecoveryAcceptanceTests));
        var revised = false;
        using var http = new HttpClient(new SourceHttpResponseHandler(_ => new(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent("{\"count\":" + (revised ? 2 : 1) + ",\"offset\":0,\"limit\":100000,\"observations\":[{\"date\":\"2020-01-01\",\"realtime_start\":\"2020-02-01\",\"value\":\"100\"}"
                + (revised ? ",{\"date\":\"2020-01-01\",\"realtime_start\":\"2020-03-01\",\"value\":\"102\"}" : "") + "]}")
        }));
        var provider = new FredAlfredMacroDataProvider(http, "fixture-key");
        var hub = new SqliteDataHubStore(database.ConnectionString, database.ConnectionString);
        await hub.InitializeAsync(CancellationToken.None);
        await hub.PersistMacroAsync(await provider.GetObservationsAsync("GDP", CancellationToken.None), CancellationToken.None);
        var cutoff = DateTimeOffset.UtcNow;

        // Act
        revised = true;
        await hub.PersistMacroAsync(await provider.GetObservationsAsync("GDP", CancellationToken.None), CancellationToken.None);
        var sources = new SqliteMacroSourceStore(database.ConnectionString);
        var original = await sources.ReadVintagesAsync("GDP", cutoff, "StrictObservedAsOf", CancellationToken.None);
        var current = await sources.ReadVintagesAsync("GDP", DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);
        var historicalCutoff = new DateTimeOffset(2020, 3, 3, 0, 0, 0, TimeSpan.Zero);

        // Assert
        Assert.That(original.Select(row => row.Value), Is.EqualTo(new[] { 100d }));
        Assert.That(current.Select(row => row.Value), Is.EqualTo(new[] { 100d, 102d }));
        Assert.That(await sources.ReadVintagesAsync("GDP", historicalCutoff, "StrictObservedAsOf", CancellationToken.None), Is.Empty);
        Assert.That((await sources.ReadVintagesAsync("GDP", historicalCutoff, "HistoricalReconstruction", CancellationToken.None)).Select(row => row.Value), Is.EqualTo(new[] { 100d, 102d }));
        Assert.That(current.All(row => row.RecordedAtUtc >= cutoff || row.Value == 100), Is.True);
        Assert.That(current.Select(row => row.Source), Is.All.EqualTo("ALFRED-vintage"));
    }

    [Test]
    public async Task PersistMacroAsync_OlderReleaseReplayedAfterRevision_DoesNotRegressCurrentProjection()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(MacroRevisionRecoveryAcceptanceTests));
        var hub = new SqliteDataHubStore(database.ConnectionString, database.ConnectionString);
        await hub.InitializeAsync(CancellationToken.None);
        await hub.PersistMacroAsync([Observation(101, FirstRelease.AddMonths(1))], CancellationToken.None);

        // Act
        await hub.PersistMacroAsync([Observation(100, FirstRelease)], CancellationToken.None);

        // Assert
        Assert.That(await ScalarAsync(database, "SELECT value FROM external_macro_observations"), Is.EqualTo(101d));
        var reconstructed = await new MacroVintageStore(database.ConnectionString).ReadAsync("GDP", FirstRelease, CancellationToken.None);
        Assert.That(reconstructed.Single().Value, Is.EqualTo(100d));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM macro_source_versions"), Is.EqualTo(2));
    }

    [Test]
    public async Task PersistMacroAsync_CorrectedValueAtSameVintage_AlignsProjectionsAndRetainsBothObservedVersions()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(MacroRevisionRecoveryAcceptanceTests));
        var hub = new SqliteDataHubStore(database.ConnectionString, database.ConnectionString);
        await hub.InitializeAsync(CancellationToken.None);
        await hub.PersistMacroAsync([Observation(100, FirstRelease)], CancellationToken.None);
        var cutoff = DateTimeOffset.UtcNow;

        // Act
        await hub.PersistMacroAsync([Observation(102, FirstRelease)], CancellationToken.None);
        await hub.PersistMacroAsync([Observation(102, FirstRelease)], CancellationToken.None);
        var native = new SqliteMacroSourceStore(database.ConnectionString);
        var beforeCorrection = await native.ReadVintagesAsync("GDP", cutoff, "StrictObservedAsOf", CancellationToken.None);
        var afterCorrection = await native.ReadVintagesAsync("GDP", DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);
        var projection = await new MacroVintageStore(database.ConnectionString).ReadAsync("GDP", DateTimeOffset.UtcNow, CancellationToken.None);

        // Assert
        Assert.That(beforeCorrection.Select(row => row.Value), Is.EqualTo(new[] { 100d }));
        Assert.That(afterCorrection.Select(row => row.Value), Is.EquivalentTo(new[] { 100d, 102d }));
        Assert.That(afterCorrection.Select(row => row.VersionId).Distinct().Count(), Is.EqualTo(2));
        Assert.That(projection.Single().Value, Is.EqualTo(102d));
        Assert.That(await ScalarAsync(database, "SELECT value FROM external_macro_observations"), Is.EqualTo(102d));
    }

    [Test]
    public async Task PersistMacroAsync_ProjectionWriteFails_RollsBackAllTablesAndResumesWithoutDuplicates()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(MacroRevisionRecoveryAcceptanceTests));
        var hub = new SqliteDataHubStore(database.ConnectionString, database.ConnectionString);
        await hub.InitializeAsync(CancellationToken.None);
        await ExecuteAsync(database, "CREATE TRIGGER fail_projection BEFORE INSERT ON external_macro_observations BEGIN SELECT RAISE(ABORT,'injected-stop'); END");

        // Act
        Assert.ThrowsAsync<SqliteException>(() => hub.PersistMacroAsync([Observation(100, FirstRelease)], CancellationToken.None));

        // Assert
        foreach (var table in new[] { "macro_source_versions", "macro_vintages", "external_macro_observations" })
        {
            Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM " + table), Is.EqualTo(0), table);
        }
        await ExecuteAsync(database, "DROP TRIGGER fail_projection");
        hub = new SqliteDataHubStore(database.ConnectionString, database.ConnectionString);
        await hub.PersistMacroAsync([Observation(100, FirstRelease)], CancellationToken.None);
        await hub.PersistMacroAsync([Observation(100, FirstRelease)], CancellationToken.None);
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM macro_source_versions"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "PRAGMA integrity_check"), Is.EqualTo("ok"));
    }

    private static MacroDataObservation Observation(double value, DateTimeOffset release) =>
        new("GDP", ObservationDate, value, release, "ALFRED-vintage");

    private static async Task<object?> ScalarAsync(SqliteTestDatabase database, string sql)
    {
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task ExecuteAsync(SqliteTestDatabase database, string sql)
    {
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
