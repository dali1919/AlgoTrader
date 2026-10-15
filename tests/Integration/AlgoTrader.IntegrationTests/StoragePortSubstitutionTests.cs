using AlgoTrader.Application.Ports;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class StoragePortSubstitutionTests
{
    [Test]
    public async Task Controller_InjectedRealAdapterDecorator_PersistsModelsWithoutControllerChanges()
    {
        await using var database = SqliteTestDatabase.Create(nameof(StoragePortSubstitutionTests));
        var observed = new ObservedPredictionStore(new PredictionSqliteStore(database.ConnectionString));
        await observed.InitializeAsync(CancellationToken.None);
        var services = new ServiceCollection();
        services.AddSingleton<IPredictionStore>(observed);
        services.AddTransient<AiModelsController>();
        using var provider = services.BuildServiceProvider();
        var controller = provider.GetRequiredService<AiModelsController>();
        var start = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var rows = Enumerable.Range(0, 100).Select(index => new EventFeatureRow(index.ToString(), start.AddDays(index),
            start.AddDays(index + 1), "policy", [index % 2 == 0 ? 1.0 : -1.0], index % 2 == 0,
            index % 2 == 0 ? 0.02 : null, index % 2 == 0 ? "https://example.org/evidence" : null)).ToArray();

        Assert.That(await controller.UpsertTrainingRowsAsync(rows, CancellationToken.None), Is.TypeOf<OkObjectResult>());
        var response = await controller.TrainModelAsync(new("policy", start.AddDays(110), new TrainingOptions(Epochs: 100, EmbargoDays: 1)), CancellationToken.None);
        var model = (ModelArtifact)((OkObjectResult)response).Value!;
        IPredictionStore restarted = new PredictionSqliteStore(database.ConnectionString);

        Assert.Multiple(() =>
        {
            Assert.That(observed.BatchWrites, Is.EqualTo(1));
            Assert.That(observed.ModelWrites, Is.EqualTo(1));
            Assert.That(provider.GetService<PredictionSqliteStore>(), Is.Null, "The controller must resolve only its storage port.");
        });
        Assert.That((await restarted.GetModelAsync(model.Id, CancellationToken.None))!.Id, Is.EqualTo(model.Id));
    }

    [Test]
    public async Task UpsertRowsAsync_InjectedPort_PreservesAtomicBatchRollback()
    {
        await using var database = SqliteTestDatabase.Create(nameof(StoragePortSubstitutionTests));
        IPredictionStore store = new ObservedPredictionStore(new PredictionSqliteStore(database.ConnectionString));
        await store.InitializeAsync(CancellationToken.None);
        var at = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var original = new EventFeatureRow("original", at, at.AddDays(1), "policy", [1.0], true, 0.02, "https://example.org/evidence");
        await store.UpsertRowsAsync([original], CancellationToken.None);

        Assert.ThrowsAsync<ArgumentException>(() => store.UpsertRowsAsync(
            [original with { Features = [999.0] }, original with { EventId = "new" }, original with { EventId = "invalid", Features = [double.NaN] }], CancellationToken.None));
        var rows = await new PredictionSqliteStore(database.ConnectionString).GetMatureRowsAsync("policy", at.AddDays(10), CancellationToken.None);

        Assert.That(rows, Has.Length.EqualTo(1));
        Assert.That(rows[0].Features, Is.EqualTo(original.Features));
    }

    [Test]
    public async Task DiscoveryRunStore_TwoInjectedDatabaseOwners_PreservesIndependentReportsAcrossRestart()
    {
        await using var first = SqliteTestDatabase.Create(nameof(StoragePortSubstitutionTests));
        await using var second = SqliteTestDatabase.Create(nameof(StoragePortSubstitutionTests));
        IDiscoveryRunStore firstStore = new SqliteDiscoveryRunStore(first.ConnectionString);
        IDiscoveryRunStore secondStore = new SqliteDiscoveryRunStore(second.ConnectionString);
        var cutoff = DateTimeOffset.UtcNow.AddDays(-1);
        var id = new string('a', 32);

        await firstStore.SaveAsync(id, cutoff, "{\"inputHash\":\"first\"}", CancellationToken.None);
        await secondStore.SaveAsync(id, cutoff, "{\"inputHash\":\"second\"}", CancellationToken.None);

        Assert.That(await new SqliteDiscoveryRunStore(first.ConnectionString).ReadAsync(id, CancellationToken.None), Is.EqualTo("{\"inputHash\":\"first\"}"));
        Assert.That(await secondStore.ReadAsync(id, CancellationToken.None), Is.EqualTo("{\"inputHash\":\"second\"}"));
        Assert.That(await firstStore.ReadAsync("absent", CancellationToken.None), Is.Null);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.ThrowsAsync<OperationCanceledException>(() => firstStore.SaveAsync("canceled", cutoff, "{}", canceled.Token));
        Assert.That(await firstStore.ReadAsync("canceled", CancellationToken.None), Is.Null);
    }
}
