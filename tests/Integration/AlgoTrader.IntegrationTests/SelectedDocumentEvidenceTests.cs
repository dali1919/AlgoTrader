using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.Host;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class SelectedDocumentEvidenceTests
{
    [Test]
    public async Task ResolveAsync_CollectionWithoutArchiveOverride_MissingVersionUsesPortContract()
    {
        await using var database = SqliteTestDatabase.Create($"EvidenceRoot/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create(nameof(SelectedDocumentEvidenceTests));
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
        builder.Services.AddKeyedSingleton<IDocumentCollectionStore>(PersistenceDomain.Macro, new SqliteDocumentCollectionStore(selected.ConnectionString));
        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();
        await HostApplicationInitializer.InitializeAsync(app);
        var reference = new EvidenceExcerptRequest("absent", new string('0', 64), "absent");

        Assert.ThrowsAsync<ArgumentException>(() => app.Services.GetRequiredService<IDocumentEvidenceResolver>()
            .ResolveAsync(reference, DateTimeOffset.UtcNow, CancellationToken.None));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ResolveAsync_DefaultOrSelectedCollection_ResolvesValidEvidenceWithoutLegacySchemas(bool selectedOwner)
    {
        await using var database = SqliteTestDatabase.Create($"EvidenceRoot/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create(nameof(SelectedDocumentEvidenceTests));
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
        if (selectedOwner)
        {
            builder.Services.AddKeyedSingleton<IDocumentCollectionStore>(PersistenceDomain.Macro, new SqliteDocumentCollectionStore(selected.ConnectionString));
            builder.Services.AddKeyedSingleton<IResearchArchive>(PersistenceDomain.Macro, new ResearchArchive(selected.ConnectionString));
        }
        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();
        await HostApplicationInitializer.InitializeAsync(app);
        var date = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var snapshot = new DocumentSnapshot("selected-evidence", "https://example.org/report", "The retained policy statement", "Publisher", date, date, date, "archive-capture");
        await app.Services.GetRequiredKeyedService<IResearchArchive>(PersistenceDomain.Macro).SaveAsync(snapshot, CancellationToken.None);
        var reference = new EvidenceExcerptRequest(snapshot.Id, ContentFingerprint.ComputeSha256Hex(snapshot.Text), "policy statement");
        var resolver = app.Services.GetRequiredService<IDocumentEvidenceResolver>();

        var evidence = await resolver.ResolveAsync(reference, date.AddDays(1), CancellationToken.None);

        var validations = app.Services.GetRequiredService<IEventEvidenceStore>();
        var validation = await validations.SaveAsync(new("selected-review", "event", "policy", true, date.AddDays(1),
            "reviewer", "manual-review", "Retained policy statement", [reference]), CancellationToken.None);
        Assert.That((await validations.GetAsync(validation.Id, CancellationToken.None))!.Evidence.Single(), Is.EqualTo(evidence));
        Assert.That(evidence.DocumentVersionId, Is.EqualTo(snapshot.Id));
        Assert.That(evidence.ContentHash, Is.EqualTo(reference.ExpectedContentHash));
        Assert.That(evidence.Excerpt, Is.EqualTo(reference.Excerpt));
        Assert.ThrowsAsync<ArgumentException>(() => resolver.ResolveAsync(reference with { ExpectedContentHash = new string('0', 64) }, date.AddDays(1), CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => resolver.ResolveAsync(reference with { Excerpt = "Absent quotation" }, date.AddDays(1), CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => resolver.ResolveAsync(reference, date.AddDays(-1), CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => resolver.ResolveAsync(reference with { DocumentVersionId = "absent" }, date.AddDays(1), CancellationToken.None));
        Assert.CatchAsync<OperationCanceledException>(() => resolver.ResolveAsync(reference, date.AddDays(1), new CancellationToken(true)));
        var otherDomain = selectedOwner ? PersistenceDomain.News : PersistenceDomain.Equity;
        await app.Services.GetRequiredKeyedService<IResearchArchive>(otherDomain)
            .SaveAsync(snapshot with { SourceUrl = "https://example.org/conflicting-owner" }, CancellationToken.None);
        Assert.ThrowsAsync<ArgumentException>(() => resolver.ResolveAsync(reference, date.AddDays(1), CancellationToken.None));
    }
}
