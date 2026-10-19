using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class MarketReconciliationCertificationTests
{
    private static readonly DateTimeOffset Session = new(2008, 9, 15, 20, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Capture = Session.AddDays(1);

    [TestCase(0.0, 0.0, 100.0)]
    [TestCase(0.0, 0.01, 101.0)]
    [TestCase(1.0, 0.0, 101.0)]
    [TestCase(0.5, 0.005, 101.0)]
    public void Select_PricesWithinDeclaredTolerance_RetainsConfiguredPriority(double absolute, double relative, double backup)
    {
        var asset = Asset(new(absolute, relative));

        var selected = Select([Row("primary", "Primary", 100), Row("backup", "Backup", backup)], asset);

        Assert.That(selected.Single().VersionId, Is.EqualTo("primary"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Select_EligibleProvidersDisagreeBeyondTolerance_RejectsRegardlessOfInputOrder(bool reverse)
    {
        var rows = new[] { Row("primary", "Primary", 100), Row("backup", "Backup", 102) };
        if (reverse)
        {
            Array.Reverse(rows);
        }

        var error = Assert.Throws<InvalidDataException>(() => Select(rows, Asset(new(0, 0.01))));

        Assert.That(error!.Message, Does.Contain("Primary").And.Contain("Backup").And.Contain("tolerance"));
    }

    [TestCase("instrument")]
    [TestCase("catalog")]
    [TestCase("size")]
    [TestCase("adjustment")]
    [TestCase("missing-instrument")]
    [TestCase("missing-catalog")]
    public void Select_IncomparableProviderEvidence_RejectsInsteadOfReconcilingDifferentProducts(string defect)
    {
        var backup = Row("backup", "Backup", 100);
        backup = defect switch
        {
            "instrument" => backup with { InstrumentId = "another" },
            "catalog" => backup with { CatalogVersionId = "another" },
            "size" => backup with { BarSize = "1w" },
            "adjustment" => backup with { Adjustment = "SplitAdjusted" },
            "missing-instrument" => backup with { InstrumentId = null },
            _ => backup with { CatalogVersionId = null }
        };

        Assert.Throws<InvalidDataException>(() => Select([Row("primary", "Primary", 100), backup], Asset(new(0, 0.01))));
    }

    [TestCase(double.NaN, 0)]
    [TestCase(double.PositiveInfinity, 0)]
    [TestCase(-1, 0)]
    [TestCase(0, double.NaN)]
    [TestCase(0, double.PositiveInfinity)]
    [TestCase(0, -1)]
    public void Select_InvalidTolerance_RejectsEvenWhenNoObservationsExist(double absolute, double relative)
    {
        Assert.Throws<ArgumentException>(() => Select([], Asset(new(absolute, relative))));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Select_MissingOrInconsistentConfiguredIdentity_RejectsReconciliation(bool missing)
    {
        var asset = Asset(new(0, 0)) with { Instrument = missing ? null : Instrument() with { Currency = "EUR" } };

        Assert.Throws<ArgumentException>(() => Select([Row("one", "Primary", 100)], asset));
    }

    [TestCase("missing")]
    [TestCase("basis")]
    [TestCase("value")]
    [TestCase("nonfinite")]
    public void Select_AdjustedReconciliationNeedsMatchingConventionAndFiniteValues(string defect)
    {
        var backup = Row("backup", "Backup", 100) with { AdjustedClose = 50, AdjustedCloseBasis = "SplitAdjusted", AdjustmentVintage = new("factor-fixture", Session, Capture, new string('a', 64)) };
        backup = defect switch
        {
            "missing" => backup with { AdjustedClose = null },
            "basis" => backup with { AdjustedCloseBasis = "SplitAndDividendAdjusted" },
            "value" => backup with { AdjustedClose = 49 },
            _ => backup with { AdjustedClose = double.PositiveInfinity }
        };
        var primary = Row("primary", "Primary", 100) with { AdjustedClose = 50, AdjustedCloseBasis = "SplitAdjusted", AdjustmentVintage = new("factor-fixture", Session, Capture, new string('a', 64)) };

        Assert.Throws<InvalidDataException>(() => Select([primary, backup], Asset(new(0, 0, true))));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void Select_InvalidRawPrice_RejectsUnreliableEvidence(double close)
    {
        Assert.Throws<InvalidDataException>(() => Select([Row("primary", "Primary", close)], Asset(new(0, 0))));
    }

    [Test]
    public void Select_AdjustedPricesAgree_AcceptsMatchingExplicitConvention()
    {
        var rows = new[] { Row("primary", "Primary", 100), Row("backup", "Backup", 100) }
            .Select(row => row with { AdjustedClose = 50, AdjustedCloseBasis = "SplitAdjusted", AdjustmentVintage = new("factor-fixture", Session, Capture, new string('a', 64)) }).ToArray();

        Assert.That(Select(rows, Asset(new(0, 0, true))).Single().Provider, Is.EqualTo("Primary"));
    }

    [Test]
    public void Select_FutureAndSupersededDisagreements_DoNotContaminateHistoricalReconciliation()
    {
        var primary = Row("primary", "Primary", 100);
        var old = Row("old", "Backup", 200) with { RecordedAtUtc = Capture.AddTicks(-1) };
        var future = Row("future", "Backup", 300) with { RecordedAtUtc = Capture.AddTicks(1) };
        var laterSession = future with { VersionId = "later-session", AvailableAtUtc = Capture.AddDays(1), RecordedAtUtc = Capture };

        var selected = Select([primary, old, Row("backup", "Backup", 100), future, laterSession], Asset(new(0, 0)));

        Assert.That(selected.Single().VersionId, Is.EqualTo("primary"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Select_ConflictingEqualCaptureRevisions_RejectsInputOrderDependentChoice(bool reverse)
    {
        var rows = new[] { Row("one", "Primary", 100), Row("two", "Primary", 101) };
        if (reverse)
        {
            Array.Reverse(rows);
        }

        Assert.Throws<InvalidDataException>(() => Select(rows, Asset(null)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Select_IdenticalEqualCaptureEvidence_UsesStableVersionId(bool reverse)
    {
        var row = Row("a", "Primary", 100);
        var rows = new[] { row, row with { VersionId = "b" } };
        if (reverse)
        {
            Array.Reverse(rows);
        }

        Assert.That(Select(rows, Asset(null)).Single().VersionId, Is.EqualTo("a"));
    }

    [Test]
    public void ToMarketDataAsset_ConfiguredTolerance_PreservesPolicyAndLegacyJsonShape()
    {
        var policy = new MarketPriceReconciliationPolicy(0.01, 0.001, true);
        var options = new DataHubAssetOptions { PriceReconciliation = policy };

        Assert.That(options.ToMarketDataAsset().PriceReconciliation, Is.SameAs(policy));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(Asset(null)), Does.Not.Contain("PriceReconciliation"));
    }

    [Test]
    public void Select_UnconfiguredProvider_CannotEnterDeclaredReconciliation()
    {
        Assert.Throws<InvalidDataException>(() => Select([Row("unknown", "Unknown", 100)], Asset(new(0, 0))));
    }

    [Test]
    public async Task Select_PersistedProviderDisagreement_BlocksResearchWithoutErasingSourceEvidence()
    {
        await using var database = SqliteTestDatabase.Create(nameof(MarketReconciliationCertificationTests));
        var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options;
        await using (var context = new TradingDbContext(options))
        {
            await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
        }
        var asset = Asset(new(0, 0.01));
        var catalog = InstrumentCatalogFactory.Create([asset], new DateOnly(2008, 1, 1));
        var store = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        await store.SaveAsync(catalog, CancellationToken.None);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var primary = new MarketBarInput("SPY", Session, 100, 100, 100, 100, 1000, "Primary",
            "spy", "SPY", catalog.Id, "Raw");
        await repository.InsertMissingAsync([primary, primary with { Provider = "Backup", Open = 102, High = 102, Low = 102, Close = 102 }], CancellationToken.None);
        var observations = await repository.ReadNativeObservationsAsync("SPY", Session, Session, "HistoricalReconstruction", CancellationToken.None);

        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(observations, asset, Session, DateTimeOffset.MaxValue));

        await new SqliteDocumentCollectionStore(database.ConnectionString).InitializeAsync(CancellationToken.None);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var runner = new DiscoveryOrchestrator(archive, new SqliteDiscoveryRunStore(database.ConnectionString), new DataHubOptions { MaxAssets = 1 }, repository, [asset], catalog);
        var controller = new AlgoTrader.Host.Controllers.DiscoveryController(runner);
        var rejection = await controller.RunFromStoredDataAsync(new(["SPY"], DateOnly.FromDateTime(Session.UtcDateTime), DateTimeOffset.UtcNow,
            AllowIncompleteCoverage: true), CancellationToken.None);
        Assert.That(rejection, Is.TypeOf<Microsoft.AspNetCore.Mvc.UnprocessableEntityObjectResult>());

        Assert.That(await repository.ReadRevisionsAsync("SPY", DateTimeOffset.MaxValue, CancellationToken.None), Has.Length.EqualTo(2));
        Assert.That((await repository.ReadAsync("SPY", Session, Session, 10, CancellationToken.None)).Single().Provider, Is.EqualTo("Primary"));
        Assert.That(StoredMarketRevisionSelector.Select(observations, asset with { PriceReconciliation = new(0, 0.03) }, Session, DateTimeOffset.MaxValue).Single().Provider,
            Is.EqualTo("Primary"));
    }

    [Test]
    public async Task RunFromStoredDataAsync_ChangedTolerance_BindsPolicyToRetainedManifestAndInputHash()
    {
        await using var database = SqliteTestDatabase.Create(nameof(MarketReconciliationCertificationTests));
        var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options;
        await using (var context = new TradingDbContext(options))
        {
            await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
        }
        await new SqliteDocumentCollectionStore(database.ConnectionString).InitializeAsync(CancellationToken.None);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var asset = Asset(new(0, 0.03));
        var catalog = InstrumentCatalogFactory.Create([asset], new DateOnly(2008, 1, 1));
        var catalogStore = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await catalogStore.InitializeAsync(CancellationToken.None);
        await catalogStore.SaveAsync(catalog, CancellationToken.None);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        await repository.UpsertAsync([new("SPY", Session, 100, 102, 98, 100, 1000, "Primary", "spy", "SPY", catalog.Id, "Raw")], CancellationToken.None);
        var capture = (await repository.ReadRevisionsAsync("SPY", DateTimeOffset.MaxValue, CancellationToken.None)).Single().CapturedAt;
        var runs = new SqliteDiscoveryRunStore(database.ConnectionString);
        var firstRunner = new DiscoveryOrchestrator(archive, runs, new DataHubOptions { MaxAssets = 1 }, repository, [asset], catalog);
        var changedRunner = new DiscoveryOrchestrator(archive, runs, new DataHubOptions { MaxAssets = 1 }, repository,
            [asset with { PriceReconciliation = new(0, 0.04) }], catalog);
        var request = new StoredDiscoveryTrainRequest(["SPY"], DateOnly.FromDateTime(Session.UtcDateTime), capture, AllowIncompleteCoverage: true);

        var first = await firstRunner.RunFromStoredDataAsync(request, CancellationToken.None);
        var changed = await changedRunner.RunFromStoredDataAsync(request, CancellationToken.None);

        Assert.That(changed.InputHash, Is.Not.EqualTo(first.InputHash));
        using var report = System.Text.Json.JsonDocument.Parse((await changedRunner.GetReportAsync(changed.RunId, CancellationToken.None))!);
        var policy = report.RootElement.GetProperty("Inputs").GetProperty("MarketInputSnapshot").GetProperty("ReconciliationPolicies").GetProperty("SPY");
        Assert.That(policy.GetProperty("RelativeTolerance").GetDouble(), Is.EqualTo(0.04));
    }

    private static NativeMarketObservation[] Select(NativeMarketObservation[] rows, MarketDataAsset asset) =>
        StoredMarketRevisionSelector.Select(rows, asset, Capture, Capture);

    private static InstrumentDefinition Instrument() => new("spy", "SPY", "SPY ETF", "USD", "ARCX", "America/New_York", "ETF", "US_ETF");

    private static MarketDataAsset Asset(MarketPriceReconciliationPolicy? policy) => new("SPY", "SPY", "USD", "US", "ETF",
        new Dictionary<string, string> { ["Primary"] = "SPY", ["Backup"] = "SPY" }, Instrument: Instrument())
    {
        PriceReconciliation = policy
    };

    private static NativeMarketObservation Row(string id, string provider, double close) => new(id, "SPY", provider,
        Session, Capture, close, close, close, close, 1000, "spy", "catalog", "1d", "Raw", "hash:" + id);
}
