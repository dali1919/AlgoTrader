using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Host;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Hosting;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class MarketResearchRoutingRegressionTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task UpsertBarsAsync_DataApiWrite_IsVisibleToRiskAfterRestart(bool customRiskPath)
    {
        await using var database = SqliteTestDatabase.Create($"MarketRiskRouting/{Guid.NewGuid():N}");
        var riskPath = customRiskPath ? Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "custom-risk.db") : null;
        string? versionId = null;
        string? contentHash = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using var app = await BuildAsync(database.DatabasePath, riskPath);
            var asset = app.Services.GetRequiredService<IReadOnlyList<MarketDataAsset>>().First();
            var at = DateTimeOffset.UtcNow.AddDays(-1);
            if (attempt == 0)
            {
                var catalog = app.Services.GetRequiredService<InstrumentCatalogSnapshot>();
                var provider = asset.ProviderSymbols.Keys.First();
                var mapping = InstrumentCatalog.Resolve(catalog, asset.Id, provider, DateOnly.FromDateTime(at.UtcDateTime));
                var controller = ActivatorUtilities.CreateInstance<MarketDataController>(app.Services);
                await controller.UpsertBarsAsync([new MarketBarInput(asset.Id, at, 125, 125, 125, 125, 1000,
                    provider, mapping.Instrument.Id, mapping.ProviderSymbol, catalog.Id)], CancellationToken.None);
            }

            var reader = app.Services.GetRequiredService<ISpecialistPersistenceProvider>().Resolve<IMarketObservationReader>(PersistenceDomain.Risk);
            var rows = await reader.ReadObservationsAsync(asset.Id, at.AddDays(-1), DateTimeOffset.UtcNow,
                "StrictObservedAsOf", CancellationToken.None);

            Assert.That(rows, Has.Length.EqualTo(1));
            Assert.That(rows[0].Close, Is.EqualTo(125));
            versionId ??= rows[0].VersionId;
            contentHash ??= rows[0].ContentHash;
            Assert.That(rows[0].VersionId, Is.EqualTo(versionId));
            Assert.That(rows[0].ContentHash, Is.EqualTo(contentHash));
            var native = await app.Services.GetRequiredService<INativeSourceVersionReader>().GetMarketAsync(versionId, CancellationToken.None);
            Assert.That(native.ContentHash, Is.EqualTo(contentHash));
            await using var legacy = new SqliteConnection("Data Source=" + Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "algtrader-industrial.db"));
            await legacy.OpenAsync();
            await using var command = legacy.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM MarketBars";
            Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.Zero, "Market writes belong only to Risk.");
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RunFromStoredDataAsync_LaterCorrection_PreservesMarketValueKnownAtCutoff(bool suppliedAdjustedClose)
    {
        await using var database = SqliteTestDatabase.Create($"DiscoveryRevisions/{Guid.NewGuid():N}");
        await using (var db = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options))
        {
            await DatabaseBootstrap.InitializeAsync(db, CancellationToken.None);
        }
        var adapters = new HistoricalDocumentAdapters(new HttpClient(), new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapters.InitializeAsync(CancellationToken.None);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var at = DateTimeOffset.UtcNow.AddDays(-2);
        var bar = new MarketBarInput("A", at, 100, 100, 100, 100, 1000, "Fixture",
            AdjustedClose: suppliedAdjustedClose ? 50 : null,
            AdjustedCloseBasis: suppliedAdjustedClose ? "SplitAndDividendAdjusted" : null);
        await repository.UpsertAsync([bar], CancellationToken.None);
        var first = (await repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None)).Single();
        var asset = new MarketDataAsset("A", "Fixture", "USD", "US", "ETF", new Dictionary<string, string>());
        var runner = new DiscoveryOrchestrator(archive, new SqliteDiscoveryRunStore(database.ConnectionString), new DataHubOptions { MaxAssets = 1 }, repository, [asset]);
        var request = new StoredDiscoveryTrainRequest(["A"], DateOnly.FromDateTime(at.UtcDateTime), first.CapturedAt,
            AllowIncompleteCoverage: true);
        var before = await runner.RunFromStoredDataAsync(request, CancellationToken.None);

        await Task.Delay(1);
        await repository.UpsertAsync([bar with { Open = 150, High = 150, Low = 150, Close = 150 }], CancellationToken.None);
        var after = await runner.RunFromStoredDataAsync(request, CancellationToken.None);

        Assert.That(after.InputHash, Is.EqualTo(before.InputHash), "Later corrections cannot change an earlier market cutoff.");
        using var report = JsonDocument.Parse((await runner.GetReportAsync(after.RunId, CancellationToken.None))!);
        Assert.That(report.RootElement.GetProperty("Inputs").GetProperty("Market")[0].GetProperty("AdjustedClose").GetDouble(), Is.EqualTo(100));
        var snapshot = report.RootElement.GetProperty("Inputs").GetProperty("MarketInputSnapshot");
        Assert.That(snapshot.GetProperty("TemporalMode").GetString(), Is.EqualTo("StrictObservedAsOf"));
        Assert.That(snapshot.GetProperty("Revisions")[0].GetProperty("VersionId").GetString(), Is.EqualTo(first.Id));
        Assert.That(snapshot.GetProperty("Revisions")[0].GetProperty("ContentHash").GetString(), Is.Not.Empty);

        var later = await runner.RunFromStoredDataAsync(request with { Cutoff = DateTimeOffset.UtcNow }, CancellationToken.None);
        using var laterReport = JsonDocument.Parse((await runner.GetReportAsync(later.RunId, CancellationToken.None))!);
        Assert.That(laterReport.RootElement.GetProperty("Inputs").GetProperty("Market")[0].GetProperty("AdjustedClose").GetDouble(), Is.EqualTo(150));
        Assert.That(later.InputHash, Is.Not.EqualTo(before.InputHash));

        var reconstruction = request with { Cutoff = at.AddDays(1), MarketTemporalMode = "HistoricalReconstruction", MarketKnownByUtc = first.CapturedAt };
        var reconstructed = await runner.RunFromStoredDataAsync(reconstruction, CancellationToken.None);
        using var reconstructedReport = JsonDocument.Parse((await runner.GetReportAsync(reconstructed.RunId, CancellationToken.None))!);
        Assert.That(reconstructed.MarketTemporalMode, Is.EqualTo("HistoricalReconstruction"));
        Assert.That(reconstructedReport.RootElement.GetProperty("Inputs").GetProperty("Market")[0].GetProperty("AdjustedClose").GetDouble(), Is.EqualTo(100));
        Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunFromStoredDataAsync(request with { Cutoff = first.CapturedAt.AddTicks(-1) }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => runner.RunFromStoredDataAsync(request with { MarketTemporalMode = "Unknown" }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => runner.RunFromStoredDataAsync(reconstruction with { MarketKnownByUtc = DateTimeOffset.UtcNow.AddDays(1) }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => runner.RunFromStoredDataAsync(request with { MarketKnownByUtc = first.CapturedAt.AddTicks(-1) }, CancellationToken.None));
    }

    [Test]
    public async Task InitializeAsync_ExistingRiskAndLaterLegacyRevision_PreservesIdentityAndRejectsConflict()
    {
        await using var database = SqliteTestDatabase.Create($"LegacyMarketTransfer/{Guid.NewGuid():N}");
        string riskConnection;
        await using (var app = await BuildAsync(database.DatabasePath, null))
        {
            riskConnection = app.Services.GetRequiredService<SpecialistDatabaseOptions>().Connection(PersistenceDomain.Risk);
        }
        var legacyConnection = "Data Source=" + Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "algtrader-industrial.db");
        var legacyRepository = new AdoMarketBarRepository(legacyConnection, NullLogger<AdoMarketBarRepository>.Instance);
        await legacyRepository.UpsertAsync([new MarketBarInput("LEGACY", DateTimeOffset.UtcNow.AddDays(-2),
            100, 100, 100, 100, 1000, "LegacyFixture")], CancellationToken.None);
        var original = (await legacyRepository.ReadRevisionsAsync("LEGACY", DateTimeOffset.UtcNow, CancellationToken.None)).Single();

        await LegacyMarketHistoryTransfer.CopyAsync(legacyConnection, riskConnection, CancellationToken.None);
        await LegacyMarketHistoryTransfer.CopyAsync(legacyConnection, riskConnection, CancellationToken.None);
        var riskRepository = new AdoMarketBarRepository(riskConnection, NullLogger<AdoMarketBarRepository>.Instance);
        var copied = await riskRepository.ReadRevisionsAsync("LEGACY", DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.That(copied, Has.Length.EqualTo(1));
        Assert.That(copied[0], Is.EqualTo(original));
        Assert.That((await legacyRepository.ReadRevisionsAsync("LEGACY", DateTimeOffset.UtcNow, CancellationToken.None)).Single(), Is.EqualTo(original));
        Assert.That((await riskRepository.ReadAsync("LEGACY", original.Bar.TimestampUtc.AddDays(-1), DateTimeOffset.UtcNow, 10, CancellationToken.None)).Single().Close, Is.EqualTo(100));

        await using var tampered = new SqliteConnection(legacyConnection);
        await tampered.OpenAsync();
        await using var command = tampered.CreateCommand();
        command.CommandText = "DROP TRIGGER immutable_market_revision; UPDATE market_bar_revisions SET captured_ticks=captured_ticks+1 WHERE id=$id";
        command.Parameters.AddWithValue("$id", original.Id);
        await command.ExecuteNonQueryAsync();
        Assert.ThrowsAsync<InvalidDataException>(() => LegacyMarketHistoryTransfer.CopyAsync(legacyConnection, riskConnection, CancellationToken.None));
        Assert.That((await riskRepository.ReadRevisionsAsync("LEGACY", DateTimeOffset.UtcNow, CancellationToken.None)).Single(), Is.EqualTo(original));
    }

    private static async Task<WebApplication> BuildAsync(string databasePath, string? riskPath)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = databasePath;
        builder.Configuration["Research:Enabled"] = "false";
        builder.Configuration["DataHub:Enabled"] = "false";
        if (riskPath is not null)
        {
            builder.Configuration["Persistence:Risk:DatabasePath"] = riskPath;
        }
        builder.Services.AddSingleton(new BusinessApplicationSelection(BusinessApplication.Data));
        await HostServiceRegistration.RegisterAsync(builder);
        var app = builder.Build();
        await HostApplicationInitializer.InitializeAsync(app);
        return app;
    }
}
