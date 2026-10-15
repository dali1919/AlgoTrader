using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using AlgoTrader.Application;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Host;
using AlgoTrader.Hosting;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using AlgoTrader.Trading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class HostPersistenceSubstitutionTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task StartAsync_ReplacedNewsCollection_CollectorEndpointsAndReplayUseSameStore(bool keyed)
    {
        await using var database = SqliteTestDatabase.Create($"HostCollection/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create(nameof(HostPersistenceSubstitutionTests));
        var documents = new SqliteDocumentCollectionStore(selected.ConnectionString);
        var builder = CreateBuilder(database.DatabasePath);
        if (keyed)
        {
            builder.Services.AddKeyedSingleton<IDocumentCollectionStore>(PersistenceDomain.News, documents);
        }
        else
        {
            builder.Services.AddSingleton<IDocumentCollectionStore>(documents);
        }
        await HostServiceRegistration.RegisterAsync(builder);
        using var payload = new MemoryStream();
        using (var zip = new ZipArchive(payload, ZipArchiveMode.Create, true))
        {
            zip.CreateEntry("20200101.export.CSV");
        }
        builder.Services.AddHttpClient("data-hub").ConfigurePrimaryHttpMessageHandler(() =>
            new SourceHttpResponseHandler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(payload.ToArray()) }));
        await using var app = builder.Build();
        await HostApplicationInitializer.InitializeAsync(app);
        HostApplicationPipeline.Configure(app);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        using var client = new HttpClient { BaseAddress = new Uri(addresses.Addresses.Single()) };
        client.DefaultRequestHeaders.Add("X-Admin-Token", "storage-test-token");

        var result = await app.Services.GetRequiredService<HistoricalDocumentAdapters>()
            .ImportGdeltDailyAsync(new(new(2020, 1, 1), new(2020, 1, 1)), CancellationToken.None);
        using var runResponse = await client.GetAsync($"/api/document-ingestion/runs/{result.RunId}");
        Assert.That(runResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var runs = await client.GetFromJsonAsync<DocumentIngestionRun[]>("/api/document-ingestion/runs");
        var items = await client.GetFromJsonAsync<DocumentIngestionItem[]>($"/api/document-ingestion/runs/{result.RunId}/items");
        var item = items!.Single();
        using var raw = await client.GetAsync($"/api/document-ingestion/items/{item.Id}/raw");
        using var replayResponse = await client.PostAsJsonAsync("/api/document-ingestion/replay",
            new DocumentReplayRequest(item.Id, "host-substitution"));
        replayResponse.EnsureSuccessStatusCode();
        var replay = await replayResponse.Content.ReadFromJsonAsync<DocumentIngestionRun>();
        using var replayRead = await client.GetAsync($"/api/document-ingestion/runs/{replay!.Id}");

        Assert.Multiple(() =>
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(runs!.Select(run => run.Id), Does.Contain(result.RunId));
            Assert.That(raw.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(replay.Pending, Is.Zero);
            Assert.That(replayRead.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(app.Services.GetRequiredService<IDocumentIngestionStore>(), Is.SameAs(documents.Ingestion));
            Assert.That(app.Services.GetRequiredService<IDocumentProvenanceStore>(), Is.SameAs(documents.Provenance));
        });
        Assert.That(await raw.Content.ReadAsByteArrayAsync(), Is.EqualTo(payload.ToArray()));
        var restarted = new SqliteDocumentCollectionStore(selected.ConnectionString);
        Assert.That((await restarted.Ingestion.GetRunAsync(replay.Id, CancellationToken.None))!.FinishedAt, Is.Not.Null);
        await app.StopAsync();
    }

    [Test]
    public async Task InitializeAsync_ReplacedDomainScopes_InitializesSelectedStoresWithoutDefaultSchemas()
    {
        await using var database = SqliteTestDatabase.Create($"HostScopes/{Guid.NewGuid():N}");
        var builder = CreateBuilder(database.DatabasePath);
        var directory = Path.GetDirectoryName(database.DatabasePath)!;
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            var connection = $"Data Source={Path.Combine(directory, domain + "-selected.db")};Pooling=False";
            builder.Services.AddKeyedSingleton<IDocumentCollectionStore>(domain, new SqliteDocumentCollectionStore(connection));
            builder.Services.AddKeyedSingleton<IResearchArchive>(domain, new ResearchArchive(connection));
        }
        builder.Services.AddSingleton(provider => provider.GetRequiredKeyedService<IResearchArchive>(PersistenceDomain.News));
        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();

        await HostApplicationInitializer.InitializeAsync(app);

        var defaults = app.Services.GetRequiredService<SpecialistDatabaseOptions>();
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            var selectedConnection = $"Data Source={Path.Combine(directory, domain + "-selected.db")};Pooling=False";
            Assert.That(await HasTableAsync(selectedConnection, "commoncrawl_captures"), Is.True, domain.ToString());
            Assert.That(await HasTableAsync(selectedConnection, "document_snapshots"), Is.True, domain.ToString());
            Assert.That(await HasTableAsync(defaults.Connection(domain), "commoncrawl_captures"), Is.False, domain.ToString());
            Assert.That(await HasTableAsync(defaults.Connection(domain), "document_snapshots"), Is.False, domain.ToString());
        }
    }

    [Test]
    public async Task InitializeAsync_ReplacedPersistencePorts_UsesSelectedBootstrapAndSkipsDefaultLegacyMigration()
    {
        await using var database = SqliteTestDatabase.Create($"HostBootstrap/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create($"SelectedBootstrap/{Guid.NewGuid():N}");
        var directory = Path.GetDirectoryName(database.DatabasePath)!;
        var legacyConnection = $"Data Source={Path.Combine(directory, "algtrader-industrial.db")};Pooling=False";
        await using (var legacy = new SqliteConnection(legacyConnection))
        {
            await legacy.OpenAsync();
            await using var command = legacy.CreateCommand();
            command.CommandText = "CREATE TABLE news_legacy_probe(id TEXT PRIMARY KEY)";
            await command.ExecuteNonQueryAsync();
        }
        var builder = CreateBuilder(database.DatabasePath);
        var selectedDomains = SpecialistDatabaseOptions.Create(Path.GetDirectoryName(selected.DatabasePath)!);
        var factory = new PooledDbContextFactory<TradingDbContext>(new DbContextOptionsBuilder<TradingDbContext>()
            .UseSqlite(selected.ConnectionString).Options);
        builder.Configuration["Persistence:Provider"] = "SelectedByDI";
        builder.Configuration["HistoricalStorage:Provider"] = "SelectedByDI";
        builder.Services.AddSingleton<ISpecialistPersistenceProvider>(new SqliteSpecialistPersistenceProvider(selectedDomains));
        builder.Services.AddSingleton<ITradingStoreInitializer>(new SqliteTradingStoreInitializer(factory));
        builder.Services.AddSingleton<IRepository>(new SqliteStore(selected.DatabasePath));
        builder.Services.AddSingleton<IMonthlyDocumentQuota>(new MonthlyDocumentQuota(selected.ConnectionString, new DocumentFilterOptions()));
        builder.Services.AddSingleton<IHistoricalStore>(new SqliteHistoricalStore(selected.ConnectionString));
        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();

        await HostApplicationInitializer.InitializeAsync(app);

        var defaults = app.Services.GetRequiredService<SpecialistDatabaseOptions>();
        Assert.Multiple(() =>
        {
            Assert.That(app.Services.GetRequiredService<ITradingStoreInitializer>(), Is.TypeOf<SqliteTradingStoreInitializer>());
            Assert.That(app.Services.GetRequiredService<IHistoricalStore>(), Is.TypeOf<SqliteHistoricalStore>());
            Assert.That(app.Services.GetRequiredService<IBudgetGuard>(), Is.SameAs(app.Services.GetRequiredService<IRepository>()));
        });
        Assert.That(await app.Services.GetRequiredService<IBudgetGuard>().GetStatusAsync(CancellationToken.None), Is.Not.Null);
        Assert.That(await HasTableAsync(selected.ConnectionString, "Orders"), Is.True);
        Assert.That(await HasTableAsync(selected.ConnectionString, "documents"), Is.True);
        Assert.That(await HasTableAsync(selected.ConnectionString, "document_analysis_quota"), Is.True);
        Assert.That(await HasTableAsync(selectedDomains.Connection(PersistenceDomain.Risk), "MarketBars"), Is.True);
        Assert.That(await HasTableAsync(legacyConnection, "Orders"), Is.False);
        Assert.That(await HasTableAsync(database.ConnectionString, "documents"), Is.False);
        Assert.That(await HasTableAsync(database.ConnectionString, "document_analysis_quota"), Is.False);
        Assert.That(await HasTableAsync(defaults.Connection(PersistenceDomain.Risk), "MarketBars"), Is.False);
        Assert.That(await HasTableAsync(defaults.Connection(PersistenceDomain.News), "news_legacy_probe"), Is.False);
    }

    [Test]
    public async Task RegisterAsync_DefaultProviders_DoesNotOpenDatabasesBeforeStartup()
    {
        await using var database = SqliteTestDatabase.Create($"HostRegistration/{Guid.NewGuid():N}");
        var builder = CreateBuilder(database.DatabasePath);

        await HostServiceRegistration.RegisterAsync(builder);

        Assert.That(Directory.GetFiles(Path.GetDirectoryName(database.DatabasePath)!, "*.db"), Is.Empty);
    }

    private static WebApplicationBuilder CreateBuilder(string databasePath)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = Path.GetDirectoryName(databasePath) });
        builder.Configuration["Research:DatabasePath"] = databasePath;
        builder.Configuration["Research:Enabled"] = "false";
        builder.Configuration["DataHub:Enabled"] = "false";
        builder.Configuration["ALGOTRADER_ADMIN_TOKEN"] = "storage-test-token";
        builder.Services.AddSingleton(new BusinessApplicationSelection(BusinessApplication.Data));
        return builder;
    }

    private static async Task<bool> HasTableAsync(string connectionString, string table)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name";
        command.Parameters.AddWithValue("$name", table);
        return Convert.ToInt64(await command.ExecuteScalarAsync()) != 0;
    }
}
