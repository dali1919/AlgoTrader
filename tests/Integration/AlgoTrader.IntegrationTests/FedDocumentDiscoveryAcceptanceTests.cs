using System.Net;
using AlgoTrader.Host;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class FedDocumentDiscoveryAcceptanceTests
{
    [Test]
    public async Task GetFedDocuments_WithoutAnInternalIdentifier_ExposesTheMacroCatalog()
    {
        await using var database = SqliteTestDatabase.Create($"FedCatalogRoot/{Guid.NewGuid():N}");
        await using var macro = SqliteTestDatabase.Create(nameof(FedDocumentDiscoveryAcceptanceTests));
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddKeyedSingleton<IDocumentCollectionStore>(PersistenceDomain.Macro, new SqliteDocumentCollectionStore(macro.ConnectionString));
        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();
        await HostApplicationInitializer.InitializeAsync(app);
        await DocumentCatalogFixture.SaveAsync(app.Services.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro),
            "discovered-fed", "https://www.federalreserve.gov/discovered.htm", "Discovered native Fed document", new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new(2025, 1, 2, 0, 0, 0, TimeSpan.Zero));
        await DocumentCatalogFixture.SaveAsync(app.Services.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro),
            "z-other-fed", "https://www.federalreserve.gov/other.htm", "Other native Fed document", new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new(2025, 1, 2, 0, 0, 0, TimeSpan.Zero));
        app.MapControllers();
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        var result = await http.GetAsync("/api/fed/documents");

        Assert.That(result.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var json = System.Text.Json.JsonDocument.Parse(await result.Content.ReadAsStringAsync());
        Assert.That(json.RootElement.GetProperty("total").GetInt32(), Is.EqualTo(2));
        var row = json.RootElement.GetProperty("documents")[0];
        Assert.That(row.GetProperty("scope").GetString(), Is.EqualTo("macro"));
        Assert.That(row.GetProperty("provider").GetString(), Is.EqualTo("fed-rss"));
        Assert.That(row.GetProperty("availabilityBasis").GetString(), Is.EqualTo("live-capture"));
        Assert.That(row.GetProperty("publicationBasis").GetString(), Is.EqualTo("archive-or-url-inferred"));
        Assert.That(row.GetProperty("capturedAt").GetDateTimeOffset(), Is.EqualTo(new DateTimeOffset(2025, 1, 2, 0, 0, 0, TimeSpan.Zero)));
        var version = Uri.EscapeDataString(row.GetProperty("versionId").GetString()!);
        Assert.That(await http.GetStringAsync("/api/document-versions/" + version + "/text?scope=macro"), Is.EqualTo("Discovered native Fed document"));
        Assert.That((await http.GetAsync("/api/document-versions/" + version + "/manifest?scope=macro")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await http.GetAsync("/api/archive/document-versions?scope=macro&provider=fed-rss")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var firstPage = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync("/api/fed/documents?limit=1&asOfUtc=2025-01-04T00:00:00Z"));
        var cursor = firstPage.RootElement.GetProperty("nextCursor").GetString()!;
        await DocumentCatalogFixture.SaveAsync(app.Services.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Macro),
            "future-fed", "https://www.federalreserve.gov/future.htm", "Future observed document", new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new(2025, 1, 5, 0, 0, 0, TimeSpan.Zero));
        using var nextPage = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync("/api/fed/documents?limit=1&cursor=" + Uri.EscapeDataString(cursor)));
        Assert.That(nextPage.RootElement.GetProperty("total").GetInt32(), Is.EqualTo(2), "Continuation freezes the original availability cutoff");
        Assert.That(nextPage.RootElement.GetProperty("documents")[0].GetProperty("documentId").GetString(), Is.EqualTo("z-other-fed"));
        Assert.That(nextPage.RootElement.GetProperty("hasMore").GetBoolean(), Is.False);
        var legacy = await http.GetAsync("/api/archive/documents");
        Assert.That(legacy.Headers.GetValues("X-Document-Scope").Single(), Is.EqualTo("news"));
    }
}
