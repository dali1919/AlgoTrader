using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Host;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class SelectedSnapshotVerificationTests
{
    [Test]
    public async Task FreezeAsync_SelectedMacroDocument_VerifiesProofAndPersistsNewsSnapshotWithoutCopyingSource()
    {
        await using var database = SqliteTestDatabase.Create($"SelectedSnapshot/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create(nameof(SelectedSnapshotVerificationTests));
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
        builder.Services.AddKeyedSingleton<IDocumentCollectionStore>(PersistenceDomain.Macro, new SqliteDocumentCollectionStore(selected.ConnectionString));
        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();
        await HostApplicationInitializer.InitializeAsync(app);
        var document = await DocumentSourceFixture.SeedAsync(selected.ConnectionString, DateTimeOffset.UtcNow.AddDays(-1));
        var reference = new AnalysisDataReference("document", document.VersionId, document.ContentHash, document.AvailableAtUtc);
        var context = new AnalysisContext("selected-document-snapshot", DateTimeOffset.UtcNow, 5, "days", "StrictObservedAsOf", "native-source-v1",
            ["policy"], [reference], "test-v1", new string('A', 64));
        var snapshots = app.Services.GetRequiredService<IInputSnapshotStore>();

        var frozen = await snapshots.FreezeAsync(context, CancellationToken.None);

        Assert.That(frozen.Context.Inputs.Single(), Is.EqualTo(reference));
        Assert.That((await snapshots.ReadAsync(context.RequestKey, CancellationToken.None))!.ContentHash, Is.EqualTo(frozen.ContentHash));
        Assert.That(app.Services.GetRequiredService<AlgoTrader.Persistence.News.NewsPersistence>().Snapshots, Is.SameAs(snapshots));
        var badHash = context with { RequestKey = "bad-hash", Inputs = [reference with { ContentHash = new string('B', 64) }] };
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(badHash, CancellationToken.None));
        Assert.That(await snapshots.ReadAsync(badHash.RequestKey, CancellationToken.None), Is.Null);
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "future", AsOfUtc = document.AvailableAtUtc.AddTicks(-1) }, CancellationToken.None));
        Assert.CatchAsync<OperationCanceledException>(() => snapshots.FreezeAsync(context with { RequestKey = "canceled" }, new CancellationToken(true)));
        Assert.ThrowsAsync<InvalidOperationException>(() => snapshots.FreezeAsync(context with { Horizon = 10 }, CancellationToken.None));
        var newsConnection = app.Services.GetRequiredService<SpecialistDatabaseOptions>().Connection(PersistenceDomain.News);
        await using (var db = new SqliteConnection(newsConnection))
        {
            await db.OpenAsync();
            await using var command = db.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail_selected_snapshot BEFORE INSERT ON agent_input_manifests WHEN NEW.id='failed-write' BEGIN SELECT RAISE(ABORT,'forced snapshot failure'); END";
            await command.ExecuteNonQueryAsync();
            Assert.ThrowsAsync<SqliteException>(() => snapshots.FreezeAsync(context with { RequestKey = "failed-write" }, CancellationToken.None));
            command.CommandText = "SELECT COUNT(*) FROM analysis_workflows WHERE id='failed-write'";
            Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.Zero);
            Assert.That(await snapshots.ReadAsync("failed-write", CancellationToken.None), Is.Null);
            command.CommandText = "DROP TRIGGER fail_selected_snapshot";
            await command.ExecuteNonQueryAsync();
        }
        Assert.That((await snapshots.FreezeAsync(context with { RequestKey = "failed-write" }, CancellationToken.None)).Id, Is.EqualTo("failed-write"));
        await using (var db = await selected.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "DROP TRIGGER immutable_extraction_seal_delete; DELETE FROM document_extraction_manifest_seals";
            await command.ExecuteNonQueryAsync();
        }
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "unsealed" }, CancellationToken.None));
        Assert.That(await snapshots.ReadAsync("unsealed", CancellationToken.None), Is.Null);
        Assert.That((await snapshots.FreezeAsync(context, CancellationToken.None)).ContentHash, Is.EqualTo(frozen.ContentHash));
    }
}
