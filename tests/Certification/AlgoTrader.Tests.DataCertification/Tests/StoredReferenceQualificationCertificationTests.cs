using System.Text.Json;
using System.Text.Json.Nodes;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class StoredReferenceQualificationCertificationTests
{
    [TestCase("catalog-missing")]
    [TestCase("catalog-future")]
    [TestCase("calendar-missing")]
    [TestCase("calendar-future")]
    [TestCase("calendar-gap")]
    [TestCase("policy-missing")]
    public async Task RunFromStoredDataAsync_QualifiedReferencesMissingOrIneligible_Rejects(string defect)
    {
        await using var database = SqliteTestDatabase.Create(nameof(StoredReferenceQualificationCertificationTests));
        var runner = await CreateRunnerAsync(database, defect);

        Assert.ThrowsAsync<InvalidDataException>(async () => await runner.RunFromStoredDataAsync(Request(true), CancellationToken.None));
    }

    [Test]
    public async Task RunFromStoredDataAsync_EligibleReferences_BindsQualificationPolicyToInputHash()
    {
        await using var database = SqliteTestDatabase.Create(nameof(StoredReferenceQualificationCertificationTests));
        var runner = await CreateRunnerAsync(database, "valid");

        var request = Request(true);
        var qualified = await runner.RunFromStoredDataAsync(request, CancellationToken.None);
        var exploratory = await runner.RunFromStoredDataAsync(request with { RequireQualifiedReferences = false }, CancellationToken.None);

        Assert.That(qualified.InputHash, Is.Not.EqualTo(exploratory.InputHash));
        Assert.That(await runner.GetReportAsync(qualified.RunId, CancellationToken.None), Does.Contain("published-captured-reference-window-v1"));
    }

    [TestCase("removed-from-config")]
    [TestCase("membership-gap")]
    public async Task RunFromStoredDataAsync_HistoricalMember_RemainsResearchableWithoutSurvivorshipBias(string scenario)
    {
        await using var database = SqliteTestDatabase.Create(nameof(StoredReferenceQualificationCertificationTests));
        var runner = await CreateRunnerAsync(database, scenario);

        var result = await runner.RunFromStoredDataAsync(Request(false), CancellationToken.None);

        Assert.That(result.MarketCoverage!.Single().IsComplete, Is.True);
        Assert.That(result.MarketCoverage!.Single().ExpectedSessions, Is.EqualTo(scenario == "membership-gap" ? 2 : 3));
    }

    private static StoredDiscoveryTrainRequest Request(bool qualified)
    {
        var request = new StoredDiscoveryTrainRequest(["SPY"], new(2008, 9, 15), DateTimeOffset.Parse("2008-09-17T23:00:00Z"),
            MarketTemporalMode: "HistoricalReconstruction", MarketKnownByUtc: DateTimeOffset.UtcNow);
        var json = JsonNode.Parse(JsonSerializer.Serialize(request))!;
        json["RequireQualifiedReferences"] = qualified;
        return json.Deserialize<StoredDiscoveryTrainRequest>()!;
    }

    private static async Task<DiscoveryOrchestrator> CreateRunnerAsync(SqliteTestDatabase database, string defect)
    {
        var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options;
        await using (var context = new TradingDbContext(options))
        {
            await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
        }
        await new SqliteDocumentCollectionStore(database.ConnectionString).InitializeAsync(CancellationToken.None);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var asset = new MarketDataAsset("SPY", "SPY", "USD", "US", "ETF", new Dictionary<string, string> { ["Primary"] = "SPY" },
            "NYSE", Instrument: new("spy", "SPY", "SPY", "USD", "ARCX", "America/New_York", "ETF", "NYSE"))
        {
            PriceReconciliation = defect == "policy-missing" ? null : new(0, 0)
        };
        var catalog = InstrumentCatalogFactory.Create([asset], new(2008, 1, 1));
        catalog = WithSources(catalog, defect, "catalog");
        if (defect == "membership-gap")
        {
            catalog = catalog with { Memberships = [new("default", "SPY", new(2008, 9, 15), new(2008, 9, 16)),
                new("default", "SPY", new(2008, 9, 17))] };
        }
        var catalogStore = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await catalogStore.InitializeAsync(CancellationToken.None);
        await catalogStore.SaveAsync(catalog, CancellationToken.None);
        var days = Enumerable.Range(15, 3).Select(day => new CalendarDay(new(2008, 9, day),
            new(2008, 9, day, 13, 30, 0, TimeSpan.Zero), new(2008, 9, day, 20, 0, 0, TimeSpan.Zero), null)).ToArray();
        var calendar = WithSources(new TradingCalendarSnapshot("calendar-v1", "NYSE", "America/New_York", "Synthetic source",
            new(2008, 9, 15), new(2008, 9, 17), days), defect, "calendar");
        var calendars = new SqliteTradingCalendarStore(database.ConnectionString);
        await calendars.InitializeAsync(CancellationToken.None);
        await calendars.SaveAsync(calendar, CancellationToken.None);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        await repository.UpsertAsync(days.Where(day => defect != "membership-gap" || day.Date.Day != 16).Select(day => new MarketBarInput("SPY", day.CloseUtc!.Value, 100, 100, 100, 100, 1,
            "Primary", "spy", "SPY", catalog.Id, "Raw")).ToArray(), CancellationToken.None);
        return new(archive, new SqliteDiscoveryRunStore(database.ConnectionString), new DataHubOptions { MaxAssets = 1 },
            repository, defect == "removed-from-config" ? [] : [asset], catalog, calendars);
    }

    private static T WithSources<T>(T snapshot, string defect, string kind)
    {
        var json = JsonNode.Parse(JsonSerializer.Serialize(snapshot))!;
        if (defect != kind + "-missing")
        {
            json["ReferenceSources"] = JsonSerializer.SerializeToNode(new[] { new
            {
                VersionId = kind + "-source-v1", Publisher = "Synthetic publisher", Url = "https://example.org/reference",
                PublishedAtUtc = defect == kind + "-future" ? "2009-01-01T00:00:00Z" : "2008-09-14T00:00:00Z",
                CapturedAtUtc = "2009-01-02T00:00:00Z", ContentSha256 = new string('a', 64),
                From = "2008-09-15", To = defect == kind + "-gap" ? "2008-09-16" : "2008-09-17"
            } });
        }
        return json.Deserialize<T>()!;
    }
}
