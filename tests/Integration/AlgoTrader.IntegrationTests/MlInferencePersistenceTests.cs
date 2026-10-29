using AlgoTrader.MachineLearning;
using AlgoTrader.Persistence.MachineLearning.Sqlite;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class MlInferencePersistenceTests
{
    [Test]
    public async Task SaveAsync_ReopenAndReplay_PreservesFirstResultAndRejectsReboundRequest()
    {
        await using var database = SqliteTestDatabase.Create("NativeInference");
        var store = new SqliteMlInferenceStore(database.ConnectionString, "technical-native-v1");
        var record = new MlInferenceRecord("technical-native-v1", "request-1", new string('A', 64), DateTimeOffset.UtcNow, "{\"value\":1}");

        var saved = await store.SaveAsync(record, CancellationToken.None);
        var reopened = new SqliteMlInferenceStore(database.ConnectionString, "technical-native-v1");
        var replay = await reopened.SaveAsync(record with { PayloadJson = "{\"value\":2}" }, CancellationToken.None);

        Assert.That(replay, Is.EqualTo(saved));
        Assert.That(await reopened.ReadAsync("request-1", CancellationToken.None), Is.EqualTo(saved));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await reopened.SaveAsync(record with { RequestSha256 = new string('B', 64) }, CancellationToken.None));
        Assert.That(await new SqliteMlInferenceStore(database.ConnectionString, "other-engine").ReadAsync("request-1", CancellationToken.None), Is.Null);
        Assert.ThrowsAsync<ArgumentException>(async () => await reopened.SaveAsync(record with { EngineId = "wrong-engine" }, CancellationToken.None));
    }

    [Test]
    public async Task ReadAsync_TamperedPayload_RejectsChecksumMismatch()
    {
        await using var database = SqliteTestDatabase.Create("NativeInferenceTamper");
        var store = new SqliteMlInferenceStore(database.ConnectionString, "technical-native-v1");
        await store.SaveAsync(new("technical-native-v1", "request-1", new string('A', 64), DateTimeOffset.UtcNow, "{}"), CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "UPDATE ml_inferences SET payload='corrupt'";

        Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync());
        command.CommandText = "DROP TRIGGER ml_inferences_immutable; UPDATE ml_inferences SET payload='corrupt'";
        await command.ExecuteNonQueryAsync();

        Assert.ThrowsAsync<InvalidDataException>(async () => await store.ReadAsync("request-1", CancellationToken.None));
    }

    [TestCase("")]
    [TestCase("../unsafe")]
    public void Validate_InvalidRequestIdentity_RejectsInput(string requestId)
    {
        var record = new MlInferenceRecord("technical-native-v1", requestId, new string('A', 64), DateTimeOffset.UtcNow, "{}");

        Assert.Throws<ArgumentException>(record.Validate);
    }
}
