using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.IntegrationTests;

public sealed class DocumentCatalogAcceptanceTests
{
    private static readonly DateTimeOffset Published = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Url = "https://www.federalreserve.gov/policy.htm";

    [Test]
    public async Task ReadAsync_LaterPartialRevision_DoesNotResurrectAnOlderCompleteVersionOrBackdateAvailability()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentCatalogAcceptanceTests));
        var store = new SqliteDocumentCollectionStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        await DocumentCatalogFixture.SaveAsync(store, "policy", Url, "Original complete statement", Published, Published.AddDays(1));
        const string revised = "Revised statement with an unresolved image table";
        await DocumentCatalogFixture.SaveAsync(store, "policy", Url, revised, Published, Published.AddDays(2), "partial", DocumentCatalogFixture.PdfManifest(revised, "ocr_required"));
        var catalog = Catalog(("macro", store));

        var before = await catalog.ReadAsync(new(Published.AddHours(1)), CancellationToken.None);
        var past = await catalog.ReadAsync(new(Published.AddDays(1), Status: "complete"), CancellationToken.None);
        var current = await catalog.ReadAsync(new(Published.AddDays(3)), CancellationToken.None);
        var completeNow = await catalog.ReadAsync(new(Published.AddDays(3), Status: "complete"), CancellationToken.None);
        var history = await catalog.ReadAsync(new(Published.AddDays(3), IncludeHistory: true), CancellationToken.None);

        Assert.That(before.Total, Is.Zero);
        Assert.That(past.Documents.Single().Status, Is.EqualTo("complete"));
        Assert.That(past.Documents.Single().AvailableAt, Is.EqualTo(Published.AddDays(1)));
        Assert.That(current.Documents.Single().Status, Is.EqualTo("partial"));
        Assert.That(current.Documents.Single().QualityReasons, Does.Contain("OcrRequired"));
        Assert.That(current.Documents.Single().HasCompleteExtraction, Is.False);
        Assert.That(completeNow.Total, Is.Zero);
        Assert.That(history.Total, Is.EqualTo(2));
        Assert.That(history.Documents.Select(row => row.IsLatestAsOf), Is.EqualTo(new[] { true, false }));
        Assert.That(history.Documents.Select(row => row.VersionId).Distinct().Count(), Is.EqualTo(2));
    }

    [Test]
    public async Task ReadAsync_SeparateOwners_PaginatesTheGlobalOrderAndRetainsScopeForCollidingVersionIds()
    {
        await using var macro = SqliteTestDatabase.Create(nameof(DocumentCatalogAcceptanceTests));
        await using var news = SqliteTestDatabase.Create(nameof(DocumentCatalogAcceptanceTests));
        var m = new SqliteDocumentCollectionStore(macro.ConnectionString);
        var n = new SqliteDocumentCollectionStore(news.ConnectionString);
        await m.InitializeAsync(CancellationToken.None);
        await n.InitializeAsync(CancellationToken.None);
        await DocumentCatalogFixture.SaveAsync(m, "shared", Url, "Macro policy statement", Published, Published.AddDays(3));
        await DocumentCatalogFixture.SaveAsync(n, "shared", Url, "News policy statement", Published, Published.AddDays(2));
        await DocumentCatalogFixture.SaveAsync(m, "older", Url + "?older", "Older statement", Published.AddDays(-1), Published.AddDays(1));
        var catalog = Catalog(("macro", m), ("news", n));

        var page = await catalog.ReadAsync(new(Published.AddDays(5), Offset: 1, Limit: 1), CancellationToken.None);
        var last = await catalog.ReadAsync(new(Published.AddDays(5), Offset: 2, Limit: 1), CancellationToken.None);
        var empty = await catalog.ReadAsync(new(Published.AddDays(5), Offset: 5, Limit: 1), CancellationToken.None);
        var scoped = await catalog.ReadAsync(new(Published.AddDays(5), Scope: "macro"), CancellationToken.None);
        var readerScopes = new DocumentReaderScopeResolver(new Dictionary<string, IDocumentContentReader> { ["macro"] = m.Content, ["news"] = n.Content },
            new Dictionary<string, IDocumentManifestReader> { ["macro"] = m.Manifests, ["news"] = n.Manifests });
        var textController = new DocumentContentController(new FederatedDocumentContentReader([m.Content, n.Content]), readerScopes);
        var manifestController = new DocumentManifestController(new FederatedDocumentManifestReader([m.Manifests, n.Manifests]), readerScopes);
        var exact = (FileStreamResult)await textController.ReadTextAsync(page.Documents.Single().VersionId, CancellationToken.None, "news");
        using var text = new StreamReader(exact.FileStream);

        Assert.That(page.Total, Is.EqualTo(3));
        Assert.That(page.HasMore, Is.True);
        Assert.That(page.Documents.Single().Scope, Is.EqualTo("news"));
        Assert.That(await text.ReadToEndAsync(), Is.EqualTo("News policy statement"));
        Assert.That(await manifestController.ReadAsync(page.Documents.Single().VersionId, CancellationToken.None, "news"), Is.InstanceOf<OkObjectResult>());
        Assert.That(last.HasMore, Is.False);
        Assert.That(last.Documents.Single().DocumentId, Is.EqualTo("older"));
        Assert.That(empty.Documents, Is.Empty);
        Assert.That(empty.Total, Is.EqualTo(3));
        Assert.That(empty.HasMore, Is.False);
        Assert.That(scoped.Total, Is.EqualTo(2));
        Assert.That(await textController.ReadTextAsync(page.Documents.Single().VersionId, CancellationToken.None, "missing"), Is.InstanceOf<BadRequestObjectResult>());
        Assert.That(await manifestController.ReadAsync(page.Documents.Single().VersionId, CancellationToken.None, "missing"), Is.InstanceOf<BadRequestObjectResult>());
    }

    [Test]
    public async Task ReadAsync_RestartedCatalog_PreservesDurableReasonsAndSeparatesLandingPagesFromOcr()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentCatalogAcceptanceTests));
        var store = new SqliteDocumentCollectionStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        foreach (var status in new[] { "complete", "landing_page_only", "partial", "failed" })
        {
            var manifest = status == "partial" ? DocumentCatalogFixture.PdfManifest(status, "ocr_required")
                : status == "failed" ? DocumentCatalogFixture.PdfManifest(status, "failed") : null;
            await DocumentCatalogFixture.SaveAsync(store, status, Url + "?" + status, status, Published, Published.AddDays(1), status, manifest);
        }
        var restarted = new SqliteDocumentCollectionStore(database.ConnectionString);
        await restarted.InitializeAsync(CancellationToken.None);
        var catalog = Catalog(("macro", restarted));

        var page = await catalog.ReadAsync(new(Published.AddDays(2), Provider: "fed-rss", PublishedFromUtc: Published, PublishedToUtc: Published), CancellationToken.None);
        var filtered = await catalog.ReadAsync(new(Published.AddDays(2), Status: "partial"), CancellationToken.None);
        var injection = await catalog.ReadAsync(new(Published.AddDays(2), SourceUrl: "' OR 1=1--"), CancellationToken.None);

        Assert.That(page.Total, Is.EqualTo(4));
        Assert.That(page.QualityCounts, Has.Count.EqualTo(4));
        Assert.That(page.QualityCounts.Values.All(count => count == 1), Is.True);
        Assert.That(page.Documents.Single(row => row.Status == "landing_page_only").QualityReasons, Is.EqualTo(new[] { "LandingPageOnly" }));
        Assert.That(page.Documents.Single(row => row.Status == "failed").QualityReasons, Does.Contain("FailedPages"));
        Assert.That(filtered.Documents.Single().QualityReasons, Is.EqualTo(new[] { "OcrRequired" }));
        Assert.That(filtered.Documents.Single().HasCompleteExtraction, Is.False);
        Assert.That(page.Documents.Single(row => row.Status == "complete").HasCompleteExtraction, Is.True);
        Assert.That(injection.Total, Is.Zero);
    }

    [TestCase("scope")]
    [TestCase("status")]
    [TestCase("limit")]
    [TestCase("offset")]
    [TestCase("dates")]
    public async Task ReadAsync_InvalidFilters_Returns400WithoutExecutingAnUnboundedQuery(string failure)
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentCatalogAcceptanceTests));
        var store = new SqliteDocumentCollectionStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var controller = new DocumentCatalogController(Catalog(("macro", store)));

        var result = await controller.ReadAsync(scope: failure == "scope" ? "missing" : null,
            status: failure == "status" ? "all" : null, limit: failure == "limit" ? 201 : 50,
            offset: failure == "offset" ? -1 : 0, publishedFromUtc: failure == "dates" ? Published.AddDays(1) : null,
            publishedToUtc: failure == "dates" ? Published : null);

        Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
        Assert.CatchAsync<OperationCanceledException>(() => Catalog(("macro", store)).ReadAsync(new(Published), new CancellationToken(true)));
    }

    [Test]
    public async Task ReadAsync_DirectSelectedCatalog_EnforcesPublicPageBounds()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentCatalogAcceptanceTests));
        await new SqliteDocumentCollectionStore(database.ConnectionString).InitializeAsync(CancellationToken.None);
        var controller = new DocumentCatalogController(new SqliteDocumentCatalogReader(database.ConnectionString));

        var result = await controller.ReadAsync(limit: 201);

        Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
    }

    [Test]
    public async Task ReadAsync_CursorAcrossEqualDatesAndOwners_ReachesEveryVersionWithoutOffsetGrowth()
    {
        await using var macro = SqliteTestDatabase.Create(nameof(DocumentCatalogAcceptanceTests));
        await using var news = SqliteTestDatabase.Create(nameof(DocumentCatalogAcceptanceTests));
        var m = new SqliteDocumentCollectionStore(macro.ConnectionString);
        var n = new SqliteDocumentCollectionStore(news.ConnectionString);
        await m.InitializeAsync(CancellationToken.None);
        await n.InitializeAsync(CancellationToken.None);
        await DocumentCatalogFixture.SaveAsync(m, "a", Url + "?a", "First", Published, Published.AddDays(1));
        await DocumentCatalogFixture.SaveAsync(m, "z", Url + "?z", "Second", Published, Published.AddDays(1));
        await DocumentCatalogFixture.SaveAsync(n, "a", Url + "?a", "Third", Published, Published.AddDays(1));
        var catalog = Catalog(("macro", m), ("news", n));
        var seen = new List<string>();
        string? cursor = null;
        do
        {
            var page = await catalog.ReadAsync(new(Published.AddDays(2), Limit: 1, Cursor: cursor), CancellationToken.None);
            Assert.That(page.Documents, Has.Length.EqualTo(1));
            Assert.That(page.Total, Is.EqualTo(3));
            seen.Add(page.Documents[0].Scope + "/" + page.Documents[0].DocumentId);
            Assert.That(page.HasMore, Is.EqualTo(page.NextCursor is not null));
            cursor = page.NextCursor;
            Assert.That(seen.Count, Is.LessThanOrEqualTo(3));
        } while (cursor is not null);

        Assert.That(seen, Is.EqualTo(new[] { "macro/a", "macro/z", "news/a" }));
    }

    [TestCase("syntax")]
    [TestCase("json")]
    [TestCase("scope")]
    [TestCase("negative")]
    [TestCase("reversed")]
    [TestCase("empty-id")]
    [TestCase("too-long")]
    [TestCase("offset")]
    public async Task ReadAsync_InvalidCursor_Returns400(string failure)
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentCatalogAcceptanceTests));
        await new SqliteDocumentCollectionStore(database.ConnectionString).InitializeAsync(CancellationToken.None);
        var controller = new DocumentCatalogController(new SqliteDocumentCatalogReader(database.ConnectionString));
        var cursor = failure switch
        {
            "syntax" => "!invalid!",
            "json" => "bm90LWpzb24",
            "scope" => new DocumentCatalogCursor(0, "missing", "id", 1).Encode(),
            "negative" => new DocumentCatalogCursor(-1, "macro", "id", 1).Encode(),
            "reversed" => new DocumentCatalogCursor(2, "macro", "id", 1).Encode(),
            "empty-id" => new DocumentCatalogCursor(0, "macro", "", 1).Encode(),
            "too-long" => new string('A', 4097),
            _ => new DocumentCatalogCursor(0, "macro", "id", 1).Encode()
        };

        var result = await controller.ReadAsync(cursor: cursor, offset: failure == "offset" ? 1 : 0);

        Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
    }

    private static FederatedDocumentCatalogReader Catalog(params (string Scope, SqliteDocumentCollectionStore Store)[] owners) =>
        new(owners.ToDictionary(owner => owner.Scope, owner => owner.Store.Catalog, StringComparer.Ordinal));
}
