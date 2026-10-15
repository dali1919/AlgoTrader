using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class NativeSourceApiTests
{
    [Test]
    public async Task ReadAndFreezeAsync_NativeReference_UsesExactReaderHashAndMapsMissingInvalidConflictAndCorruption()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NativeSourceApiTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var macro = new SqliteMacroSourceStore(database.ConnectionString);
        await macro.InitializeAsync(CancellationToken.None);
        var equity = new SqliteCorporateReportStore(database.ConnectionString);
        await equity.InitializeAsync(CancellationToken.None);
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        await macro.SaveAsync("GDP", DateOnly.FromDateTime(now.AddYears(-1).UtcDateTime), 100, now.AddDays(-1), "ALFRED-vintage", CancellationToken.None);
        var controller = new SourcesController(macro, new SqliteMarketObservationReader(database.ConnectionString),
            new SqliteNewsSourceStore(database.ConnectionString), new SqliteNewsArticleReader(database.ConnectionString), equity, snapshots,
            new SecCorporateReportImporter(http, new SqliteSecReportPersistence(database.ConnectionString), new SecSourceOptions()));

        var read = (OkObjectResult)await controller.ReadMacroAsync("GDP");
        var source = ((NativeSourceEnvelope<NativeMacroVintage>[])read.Value!).Single();
        var context = new AnalysisContext("api-snapshot", DateTimeOffset.UtcNow.AddSeconds(1), 5, "days", "StrictObservedAsOf", "native-source-v1",
            ["GDP"], [source.Reference], "test-v1", new string('A', 64));
        var frozen = (OkObjectResult)await controller.FreezeAsync(context, CancellationToken.None);

        Assert.That(((VerifiedInputSnapshot)frozen.Value!).Context.Inputs.Single(), Is.EqualTo(source.Reference));
        Assert.That(await controller.ReadSnapshotAsync(context.RequestKey, CancellationToken.None), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.ReadSnapshotAsync("missing", CancellationToken.None), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.FreezeAsync(context with { Horizon = 10 }, CancellationToken.None), Is.TypeOf<ConflictObjectResult>());
        Assert.That(await controller.ReadMacroAsync("GDP", temporalMode: "unknown"), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.ReadMarketAsync("SPY", now.AddDays(-1), now), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.ReadMarketAsync("SPY", now.AddDays(1), now), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.ReadNewsAsync(), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.ReadNewsAsync(limit: 0), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.ReadArticleAsync("missing"), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.ReadEquityAsync("sec:0000320193"), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.ImportSecAsync("0000320193", CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        var manifestController = new DocumentManifestController(new SqliteDocumentManifestReader(database.ConnectionString));
        Assert.That(await manifestController.ReadAsync("missing", CancellationToken.None), Is.TypeOf<NotFoundResult>());
        Assert.That(await manifestController.ReadAsync("", CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        await using var db = await database.OpenConnectionAsync();
        await using var corrupt = db.CreateCommand();
        corrupt.CommandText = "DROP TRIGGER immutable_input_manifest_update; UPDATE agent_input_manifests SET content_hash='BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB'";
        await corrupt.ExecuteNonQueryAsync();
        Assert.That(await controller.ReadSnapshotAsync(context.RequestKey, CancellationToken.None), Is.TypeOf<UnprocessableEntityObjectResult>());
    }
}
