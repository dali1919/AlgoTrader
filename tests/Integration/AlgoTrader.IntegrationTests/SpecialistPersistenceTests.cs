using AlgoTrader.Persistence;
using AlgoTrader.Infrastructure;
using AlgoTrader.Application.Ports;
using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.Persistence.Macro;
using Microsoft.Data.Sqlite;
using AlgoTrader.HostV6;
using AlgoTrader.DocumentProcessing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

[TestFixture]
public sealed class SpecialistPersistenceTests
{
    [Test]
    public async Task SaveAsync_DocumentInAnotherDatabase_FreezesVerifiedEvidenceLocally()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var source = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "news.db"), Pooling = false }.ToString();
        var target = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "research.db"), Pooling = false }.ToString();
        try
        {
            using var http = new HttpClient();
            foreach (var connection in new[] { source, target })
            {
                await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(connection), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
                await new ResearchArchive(connection).InitializeAsync(CancellationToken.None);
            }
            const string text = "The committee announced a rate decision.";
            var published = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
            await new ResearchArchive(source).SaveAsync(new("cross-domain", "https://example.org/article", text, "Publisher", published, published, published, "archive-capture"), CancellationToken.None);
            var resolver = new SpecialistDocumentEvidenceResolver([target, source]);
            var store = new SqliteEventEvidenceStore(target, documentaryEvidence: resolver);
            await store.InitializeAsync(CancellationToken.None);
            var reference = new EvidenceExcerptRequest("cross-domain", ContentFingerprint.ComputeSha256Hex(text), text);
            var request = new EventValidationRequest("cross-validation", "event", "policy", true, published.AddDays(1), "reviewer", "manual-review", "Documented decision", [reference]);

            var saved = await store.SaveAsync(request, CancellationToken.None);

            Assert.That(saved.Evidence.Single().ContentHash, Is.EqualTo(reference.ExpectedContentHash));
            Assert.That((await store.GetAsync(request.Id, CancellationToken.None))?.Evidence.Single().DocumentVersionId, Is.EqualTo(reference.DocumentVersionId));
            Assert.ThrowsAsync<ArgumentException>(() => resolver.ResolveAsync(reference with { ExpectedContentHash = new string('B', 64) }, request.ReviewedAt, CancellationToken.None));
            Assert.ThrowsAsync<ArgumentException>(() => resolver.ResolveAsync(reference, published.AddDays(-1), CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Test]
    public async Task FreezeAsync_MacroSource_PersistsOnlyInMacroAndReplaysAfterRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var options = SpecialistDatabaseOptions.Create(directory);
            var provider = new SqliteSpecialistPersistenceProvider(options);
            await provider.InitializeAsync(CancellationToken.None);
            var store = provider.Resolve<IMacroSourceStore>(PersistenceDomain.Macro);
            var published = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
            await store.SaveAsync("FEDFUNDS", new(2019, 12, 1), 1.5, published, "ALFRED", CancellationToken.None);
            var sources = await store.ReadVintagesAsync("FEDFUNDS", DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);
            var context = new AnalysisContext("isolated-macro", DateTimeOffset.UtcNow, 1, "months", "StrictObservedAsOf", "native-source-v1",
                ["FEDFUNDS"], [NativeSourceEnvelopeFactory.Create(sources.Single()).Reference], "test-v1", new string('A', 64));

            var snapshot = await new SpecialistSnapshotRouter(provider).FreezeAsync(context, CancellationToken.None);
            var result = new AgentResultEnvelope("macro-isolation", "Macro", snapshot.Context, "complete", "Macro/2", "{\"level\":1.5}", DateTimeOffset.UtcNow, [], []);
            await new SpecialistResultRouter(provider).SaveResultAsync(result, CancellationToken.None);
            var router = new SpecialistResultRouter(provider);
            await router.InitializeAsync(CancellationToken.None);
            await router.SaveContextAsync(snapshot.Context, CancellationToken.None);
            Assert.That((await router.GetResultAsync(result.Id, CancellationToken.None))?.Id, Is.EqualTo(result.Id));
            Assert.That(await router.GetResultAsync("absent", CancellationToken.None), Is.Null);
            Assert.ThrowsAsync<ArgumentException>(() => router.SaveResultAsync(result with { Agent = "Unknown" }, CancellationToken.None));
            Assert.That((await new SpecialistSnapshotRouter(provider).ReadAsync(context.RequestKey, CancellationToken.None))?.ContentHash, Is.EqualTo(snapshot.ContentHash));
            Assert.That(await new SpecialistSnapshotRouter(provider).ReadAsync("absent", CancellationToken.None), Is.Null);
            Assert.That(new MacroPersistence(provider).Results, Is.SameAs(provider.Resolve<IAgentContractStore>(PersistenceDomain.Macro)));
            Assert.That(new AlgoTrader.Persistence.Equity.EquityPersistence(provider).Snapshots, Is.SameAs(provider.Resolve<IInputSnapshotStore>(PersistenceDomain.Equity)));
            Assert.That(new AlgoTrader.Persistence.News.NewsPersistence(provider).Sources, Is.SameAs(provider.Resolve<INativeSourceVersionReader>(PersistenceDomain.News)));
            Assert.That(new AlgoTrader.Persistence.Risk.RiskPersistence(provider).Results, Is.SameAs(provider.Resolve<IAgentContractStore>(PersistenceDomain.Risk)));
            using var http = new HttpClient();
            foreach (var domain in new[] { PersistenceDomain.Macro, PersistenceDomain.Equity, PersistenceDomain.News })
            {
                await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(options.Connection(domain), initializeNewsSources: false), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
            }
            Assert.That(await new SpecialistDocumentManifestReader(options).ReadManifestAsync("absent", CancellationToken.None), Is.Null);
            Assert.ThrowsAsync<KeyNotFoundException>(() => new SpecialistDocumentContentReader(options, new ContentStorageOptions()).GetDescriptorAsync("absent", CancellationToken.None));
            var sourceRouter = new SpecialistSourceRouter(provider);
            Assert.That((await sourceRouter.GetMacroAsync(sources.Single().VersionId, CancellationToken.None)).VersionId, Is.EqualTo(sources.Single().VersionId));
            Assert.ThrowsAsync<KeyNotFoundException>(() => sourceRouter.GetFilingAsync("absent", CancellationToken.None));
            Assert.ThrowsAsync<KeyNotFoundException>(() => sourceRouter.GetNewsEventAsync("absent", CancellationToken.None));
            Assert.ThrowsAsync<KeyNotFoundException>(() => sourceRouter.GetMarketAsync("absent", CancellationToken.None));
            Assert.ThrowsAsync<KeyNotFoundException>(() => sourceRouter.GetDocumentAsync("absent", CancellationToken.None));
            var restarted = new SqliteSpecialistPersistenceProvider(options);
            await restarted.InitializeAsync(CancellationToken.None);

            Assert.That((await new SpecialistSnapshotRouter(restarted).FreezeAsync(context, CancellationToken.None)).ContentHash, Is.EqualTo(snapshot.ContentHash));
            Assert.That((await restarted.Resolve<IAgentContractStore>(PersistenceDomain.Macro).GetResultAsync(result.Id, CancellationToken.None))?.PayloadJson, Is.EqualTo(result.PayloadJson));
            foreach (var domain in new[] { PersistenceDomain.Equity, PersistenceDomain.News, PersistenceDomain.Risk })
            {
                Assert.That(await restarted.Resolve<IAgentContractStore>(domain).GetResultAsync(result.Id, CancellationToken.None), Is.Null);
                Assert.That(await restarted.Resolve<IInputSnapshotStore>(domain).ReadAsync(context.RequestKey, CancellationToken.None), Is.Null);
            }
            Assert.ThrowsAsync<InvalidOperationException>(() => new SpecialistSnapshotRouter(restarted).FreezeAsync(context with { Horizon = 2 }, CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Test]
    public async Task MigrateAsync_LegacyMacroVintage_PreservesVersionAndLeavesOriginalUntouched()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "legacy.db"), Pooling = false }.ToString();
        try
        {
            var legacy = new SqliteMacroSourceStore(connection);
            await legacy.InitializeAsync(CancellationToken.None);
            await legacy.SaveAsync("CPIAUCSL", new(2020, 1, 1), 250, new(2020, 2, 1, 0, 0, 0, TimeSpan.Zero), "ALFRED", CancellationToken.None);
            var before = await legacy.ReadVintagesAsync("CPIAUCSL", DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);
            var snapshots = new SqliteInputSnapshotStore(connection);
            await snapshots.InitializeAsync(CancellationToken.None);
            var context = new AnalysisContext("migrated-macro", DateTimeOffset.UtcNow, 1, "months", "StrictObservedAsOf", "native-source-v1",
                ["CPIAUCSL"], [NativeSourceEnvelopeFactory.Create(before.Single()).Reference], "test-v1", new string('A', 64));
            var frozen = await snapshots.FreezeAsync(context, CancellationToken.None);
            var contracts = new SqliteAgentContractStore(connection);
            await contracts.SaveResultAsync(new("migrated-result", "Macro", frozen.Context, "complete", "Macro/2", "{}", DateTimeOffset.UtcNow, [], []), CancellationToken.None);
            var options = SpecialistDatabaseOptions.Create(directory);

            await LegacySpecialistMigration.MigrateAsync(connection, options, CancellationToken.None);
            await LegacySpecialistMigration.MigrateAsync(connection, options, CancellationToken.None);
            var provider = new SqliteSpecialistPersistenceProvider(options);
            await provider.InitializeAsync(CancellationToken.None);
            var migrated = await provider.Resolve<IMacroSourceStore>(PersistenceDomain.Macro).ReadVintagesAsync("CPIAUCSL", DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);

            Assert.That(migrated, Is.EqualTo(before));
            Assert.That(await provider.Resolve<IInputSnapshotStore>(PersistenceDomain.Macro).ReadAsync(context.RequestKey, CancellationToken.None), Is.Not.Null);
            foreach (var domain in new[] { PersistenceDomain.Equity, PersistenceDomain.News, PersistenceDomain.Risk })
            {
                Assert.That(await provider.Resolve<IInputSnapshotStore>(domain).ReadAsync(context.RequestKey, CancellationToken.None), Is.Null);
                Assert.That(await provider.Resolve<IAgentContractStore>(domain).GetResultAsync("migrated-result", CancellationToken.None), Is.Null);
            }
            Assert.That(await legacy.ReadVintagesAsync("CPIAUCSL", DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None), Is.EqualTo(before));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Test]
    public async Task InitializeAsync_FourScopes_UsesDistinctDatabasesAndLocalResults()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var options = SpecialistDatabaseOptions.Create(directory);
            var provider = new SqliteSpecialistPersistenceProvider(options);
            await provider.InitializeAsync(CancellationToken.None);

            foreach (var domain in Enum.GetValues<PersistenceDomain>())
            {
                await using var db = new SqliteConnection(options.Connection(domain));
                await db.OpenAsync();
                await using var command = db.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM agent_results";
                Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(0L));
                Assert.That(provider.Resolve<IAgentContractStore>(domain), Is.Not.SameAs(provider.Resolve<IAgentContractStore>((PersistenceDomain)(((int)domain + 1) % 4))));
            }
            Assert.That(options.Paths.Values.Distinct().Count(), Is.EqualTo(4));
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

    [Test]
    public void Validate_ReusedDatabasePath_RejectsCrossDomainSharing()
    {
        var options = SpecialistDatabaseOptions.Create(Path.GetTempPath());
        options.Paths[PersistenceDomain.Risk] = options.Paths[PersistenceDomain.News];

        Assert.Throws<ArgumentException>(options.Validate);
    }
}
