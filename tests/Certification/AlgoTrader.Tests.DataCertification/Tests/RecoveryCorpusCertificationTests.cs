using System.Text;
using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class RecoveryCorpusCertificationTests
{
    [Test]
    public async Task InitializeAsync_ProductionSchemaAndImmutableFixtures_EmitReproducibleRecoveryCorpus()
    {
        var output = Path.Combine(TestContext.CurrentContext.WorkDirectory, "TestResults", "DataCertification");
        var directory = Path.Combine(output, "recovery-corpus-" + Guid.NewGuid().ToString("N"));
        var options = SpecialistDatabaseOptions.Create(directory);
        var provider = new SqliteSpecialistPersistenceProvider(options);
        await provider.InitializeAsync(CancellationToken.None);
        var published = new DateTimeOffset(2008, 9, 15, 20, 0, 0, TimeSpan.Zero);
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            await provider.Resolve<IDocumentCollectionStore>(domain).InitializeAsync(CancellationToken.None);
            var url = "https://example.org/recovery-fixture/" + domain;
            await new SqliteDocumentProvenanceStore(options.Connection(domain)).SaveCaptureAsync(new("recovery-fixture-" + domain,
                url, url, published, 200, "text/plain", null, null, Encoding.UTF8.GetBytes("Synthetic immutable recovery input: " + domain), true, null), CancellationToken.None);
        }
        var market = provider.Resolve<IMarketBarRepository>(PersistenceDomain.Risk);
        var bar = new MarketBarInput("SPY", published, 100, 102, 98, 100, 1000, "Fixture", AdjustedClose: 50, AdjustedCloseBasis: "SplitAdjusted");
        await market.UpsertAsync([bar], CancellationToken.None);
        await market.UpsertAsync([bar with { AdjustedClose = 49 }], CancellationToken.None);
        var macro = provider.Resolve<AlgoTrader.Persistence.Macro.IMacroSourceStore>(PersistenceDomain.Macro);
        await macro.SaveAsync("GDP", new DateOnly(2008, 1, 1), 100, published, "Fixture", CancellationToken.None);
        await macro.SaveAsync("GDP", new DateOnly(2008, 1, 1), 101, published.AddMonths(1), "Fixture", CancellationToken.None);
        var content = Path.Combine(directory, "external-content");
        Directory.CreateDirectory(content);
        await File.WriteAllTextAsync(Path.Combine(content, "fixture.txt"), "Synthetic external document content: é €");
        var configuration = new
        {
            Databases = options.Paths.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value),
            ContentRoots = new Dictionary<string, string> { ["documents"] = content },
            Scope = "Synthetic production-schema recovery drill; not operational corpus qualification"
        };
        var path = Path.Combine(output, "recovery-configuration.json");

        SqliteConnection.ClearAllPools();
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(configuration, new JsonSerializerOptions { WriteIndented = true }));

        Assert.That(await market.ReadRevisionsAsync("SPY", DateTimeOffset.MaxValue, CancellationToken.None), Has.Length.EqualTo(2));
        Assert.That(await macro.ReadVintagesAsync("GDP", DateTimeOffset.MaxValue, "HistoricalReconstruction", CancellationToken.None), Has.Length.EqualTo(2));
        Assert.That(options.Paths.Values.All(File.Exists), Is.True);
        TestContext.AddTestAttachment(path, "Input paths for the offline recovery drill; the corpus is synthetic");
    }
}
