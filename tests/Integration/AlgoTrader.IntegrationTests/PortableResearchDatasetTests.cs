using System.Security.Cryptography;
using System.Text;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class PortableResearchDatasetTests
{
    [Test]
    public async Task Export_FreshIsolatedDatabase_ReproducesCatalogDatasetAndSourceManifest()
    {
        await using var original = SqliteTestDatabase.Create(nameof(PortableResearchDatasetTests));
        await using var destination = SqliteTestDatabase.Create(nameof(PortableResearchDatasetTests));
        var at = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var catalog = new InstrumentCatalogSnapshot("catalog", [new("instrument", "SPY", "Proxy", "USD", "NYSE", "UTC", "ETF", "US")],
            [new("SPX", "Index")], [new("instrument", "provider", "SPY", new(2016, 1, 1))],
            [new("SPX", "instrument", true, "Fixed basket approximation", new(2016, 1, 1))], [new("default", "SPX", new(2016, 1, 1))]);
        var snapshot = new TrainingDatasetSnapshot("dataset", "catalog", "instrument", "research",
            new("feature", ["return"], "Prior session return"), new("label", 2, "Two calendar days"),
            [new("event", at, at, [0.01])], [new("event", at, at.AddDays(2), at.AddDays(3), true, 0.02)]);
        var sources = new[] { "market", "macro", "document" }.Select(family =>
        {
            var payload = "{\"nativeVersion\":\"" + family + "-1\"}";
            return new ResearchSourcePayload(new(family, family + "-1", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))), at), payload);
        }).ToArray();
        var originalCatalog = new SqliteInstrumentCatalogStore(original.ConnectionString);
        await originalCatalog.InitializeAsync(CancellationToken.None);
        await originalCatalog.SaveAsync(catalog, CancellationToken.None);
        var sourceStore = new SqliteTrainingDatasetStore(original.ConnectionString);
        await sourceStore.InitializeAsync(CancellationToken.None);
        await sourceStore.SaveAsync(snapshot, CancellationToken.None);
        var package = new PortableResearchDataset(1, new("research", at, 2, "days", "HistoricalReconstruction", "v1", ["SPY"],
            sources.Select(row => row.Reference).ToArray(), "v1", new string('A', 64)), catalog,
            (await sourceStore.GetAsync("dataset", CancellationToken.None))!, sources);

        var exported = ResearchDatasetArchive.Export(package);
        var imported = ResearchDatasetArchive.Import(exported);
        var targetCatalog = new SqliteInstrumentCatalogStore(destination.ConnectionString);
        await targetCatalog.InitializeAsync(CancellationToken.None);
        await targetCatalog.SaveAsync(imported.Catalog, CancellationToken.None);
        var targetStore = new SqliteTrainingDatasetStore(destination.ConnectionString);
        await targetStore.InitializeAsync(CancellationToken.None);
        await targetStore.SaveAsync(imported.Dataset, CancellationToken.None);
        var restarted = new SqliteTrainingDatasetStore(destination.ConnectionString);
        var reread = await restarted.GetAsync("dataset", CancellationToken.None);

        Assert.That(ResearchDatasetArchive.Export(imported with { Dataset = reread! }), Is.EqualTo(exported));
        Assert.That(imported.Sources.Select(row => row.PayloadJson), Is.EquivalentTo(sources.Select(row => row.PayloadJson)));
        Assert.ThrowsAsync<InvalidOperationException>(() => targetStore.SaveAsync(imported.Dataset with
            { Observations = [imported.Dataset.Observations[0] with { Values = [999.0] }] }, CancellationToken.None));
        var directory = new DirectoryInfo(Environment.CurrentDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AlgoTrader.sln")))
        {
            directory = directory.Parent;
        }
        var root = directory?.FullName ?? throw new InvalidOperationException("Repository root is required.");
        var output = Path.Combine(root, "TestResults", "Lot5");
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output, "portable-archive.json"), exported);
    }
}
