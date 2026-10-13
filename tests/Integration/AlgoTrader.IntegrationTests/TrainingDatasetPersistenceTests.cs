using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.IntegrationTests;

public sealed class TrainingDatasetPersistenceTests
{
    private static readonly DateTimeOffset AsOf = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task SaveAsync_ReplayRestartAndMultipleHorizons_PreservesSeparateFeaturesAndLabels()
    {
        await using var database = SqliteTestDatabase.Create(nameof(TrainingDatasetPersistenceTests));
        var store = await InitializeAsync(database);
        var initial = Snapshot();

        await store.SaveAsync(initial, CancellationToken.None);
        await store.SaveAsync(initial, CancellationToken.None);
        await store.SaveAsync(initial with { Id = "long", OutcomeDefinition = new("label-long", 10, "Ten calendar days"),
            Labels = [initial.Labels[0] with { OutcomeKnownAt = AsOf.AddDays(10), AvailableAt = AsOf.AddDays(11) }] }, CancellationToken.None);
        var restarted = new SqliteTrainingDatasetStore(database.ConnectionString);
        await restarted.InitializeAsync(CancellationToken.None);
        var loaded = await restarted.GetAsync("dataset", CancellationToken.None);
        var longer = await restarted.GetAsync("long", CancellationToken.None);

        Assert.That(loaded!.Observations[0].Values, Is.EqualTo(new[] { 1.0 }));
        Assert.That(longer!.OutcomeDefinition.HorizonDays, Is.EqualTo(10));
        Assert.That(loaded.OutcomeDefinition.HorizonDays, Is.EqualTo(2));
        Assert.That(await restarted.GetAsync("missing", CancellationToken.None), Is.Null);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM training_feature_observations;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(2));
        command.CommandText = "SELECT COUNT(*) FROM training_outcome_labels;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(2));
    }

    [TestCase("dataset")]
    [TestCase("schema")]
    [TestCase("label")]
    public async Task SaveAsync_ReusedImmutableIdentity_RejectsConflictsWithoutPartialWrites(string conflict)
    {
        await using var database = SqliteTestDatabase.Create(nameof(TrainingDatasetPersistenceTests));
        var store = await InitializeAsync(database);
        var initial = Snapshot();
        await store.SaveAsync(initial, CancellationToken.None);
        var changed = conflict switch
        {
            "schema" => initial with { Id = "new", FeatureSchema = initial.FeatureSchema with { FeatureNames = ["different"] } },
            "label" => initial with { Id = "new", OutcomeDefinition = initial.OutcomeDefinition with { Definition = "different" } },
            _ => initial with { Observations = [initial.Observations[0] with { Values = [999.0] }] }
        };

        Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(changed, CancellationToken.None));

        Assert.That(await store.GetAsync("new", CancellationToken.None), Is.Null);
        Assert.That((await store.GetAsync("dataset", CancellationToken.None))!.Observations[0].Values, Is.EqualTo(new[] { 1.0 }));
    }

    [Test]
    public async Task SaveAsync_UnknownInstrumentAndCancelledWrite_RollBackDefinitionsAndDataset()
    {
        await using var database = SqliteTestDatabase.Create(nameof(TrainingDatasetPersistenceTests));
        var store = await InitializeAsync(database);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(Snapshot() with { InstrumentId = "missing" }, CancellationToken.None));
        Assert.CatchAsync<OperationCanceledException>(() => store.SaveAsync(Snapshot(), cancellation.Token));

        Assert.That(await store.GetAsync("dataset", CancellationToken.None), Is.Null);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM training_feature_schemas;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.Zero);
    }

    [Test]
    public async Task SaveAsync_FailedLabelInsert_RollsBackWholeSnapshot()
    {
        await using var database = SqliteTestDatabase.Create(nameof(TrainingDatasetPersistenceTests));
        var store = await InitializeAsync(database);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER reject_training_label BEFORE INSERT ON training_outcome_labels BEGIN SELECT RAISE(ABORT,'Injected failure'); END;";
        await command.ExecuteNonQueryAsync();

        Assert.ThrowsAsync<SqliteException>(() => store.SaveAsync(Snapshot(), CancellationToken.None));

        Assert.That(await store.GetAsync("dataset", CancellationToken.None), Is.Null);
        command.CommandText = "SELECT COUNT(*) FROM training_feature_observations;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.Zero);
    }

    [Test]
    public async Task GetAsync_TamperingAndRelationalMutation_RejectsUnreliableEvidence()
    {
        await using var database = SqliteTestDatabase.Create(nameof(TrainingDatasetPersistenceTests));
        var store = await InitializeAsync(database);
        await store.SaveAsync(Snapshot(), CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "UPDATE training_feature_observations SET values_json='[99]';";

        Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync());
        command.CommandText = "DELETE FROM training_outcome_labels;";
        Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync());
        command.CommandText = "DROP TRIGGER immutable_training_dataset_update; UPDATE training_dataset_versions SET content_hash='corrupted';";
        await command.ExecuteNonQueryAsync();

        Assert.ThrowsAsync<InvalidDataException>(() => store.GetAsync("dataset", CancellationToken.None));
    }

    [TestCase("feature")]
    [TestCase("label")]
    public async Task SaveAsync_DirectAppendAfterSnapshotCompletion_RejectsProjectionMutation(string relation)
    {
        await using var database = SqliteTestDatabase.Create(nameof(TrainingDatasetPersistenceTests));
        var store = await InitializeAsync(database);
        var snapshot = Snapshot();
        await store.SaveAsync(snapshot with
        {
            Observations = [snapshot.Observations[0], snapshot.Observations[0] with { EventId = "second" }]
        }, CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = relation == "feature"
            ? "INSERT INTO training_feature_observations SELECT dataset_id,'unexpected',as_of_ticks,available_ticks,values_json FROM training_feature_observations WHERE event_id='event';"
            : "INSERT INTO training_outcome_labels SELECT dataset_id,'second',as_of_ticks,known_ticks,available_ticks,occurred,forward_return,evidence_url FROM training_outcome_labels;";

        Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync());

        Assert.That((await store.GetAsync("dataset", CancellationToken.None))!.Labels, Has.Length.EqualTo(1));
    }

    private static async Task<SqliteTrainingDatasetStore> InitializeAsync(SqliteTestDatabase database)
    {
        var catalogs = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await catalogs.InitializeAsync(CancellationToken.None);
        await catalogs.SaveAsync(new("catalog", [new("instrument", "ETF", "ETF", "USD", "US_LISTED", "UTC", "ETF", "US_ETF")],
            [new("INDEX", "Index")], [new("instrument", "provider", "ETF", new(2020, 1, 1))],
            [new("INDEX", "instrument", true, "Approximation", new(2020, 1, 1))],
            [new("default", "INDEX", new(2020, 1, 1))]), CancellationToken.None);
        var store = new SqliteTrainingDatasetStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        return store;
    }

    private static TrainingDatasetSnapshot Snapshot() => new("dataset", "catalog", "instrument", "policy",
        new("schema", ["z-score"], "Standardized return"), new("label", 2, "Two calendar day return"),
        [new("event", AsOf, AsOf, [1.0])], [new("event", AsOf, AsOf.AddDays(2), AsOf.AddDays(3), true, 0.02)]);
}
