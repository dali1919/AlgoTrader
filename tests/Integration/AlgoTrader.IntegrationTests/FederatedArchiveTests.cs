using AlgoTrader.Host;
using AlgoTrader.HostV6;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class FederatedArchiveTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task ReadWindowAsync_DuplicateIdentity_DeduplicatesOrRejectsConflictingText(bool conflict)
    {
        await using var first = SqliteTestDatabase.Create(nameof(FederatedArchiveTests));
        await using var second = SqliteTestDatabase.Create(nameof(FederatedArchiveTests));
        await new SqliteDocumentCollectionStore(first.ConnectionString).InitializeAsync(CancellationToken.None);
        await new SqliteDocumentCollectionStore(second.ConnectionString).InitializeAsync(CancellationToken.None);
        var primary = new ResearchArchive(first.ConnectionString);
        var additional = new ResearchArchive(second.ConnectionString);
        await primary.InitializeAsync(CancellationToken.None);
        await additional.InitializeAsync(CancellationToken.None);
        var date = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var snapshot = new DocumentSnapshot("shared", "https://example.org/report", "The archived policy statement", "Publisher", date, date, date, "archive-capture");
        await primary.SaveAsync(snapshot, CancellationToken.None);
        await additional.SaveAsync(snapshot with { Text = conflict ? "Conflicting archived policy statement" : snapshot.Text }, CancellationToken.None);
        await additional.SaveAsync(snapshot with { Id = "second", FirstAvailableAt = date.AddDays(1), CollectedAt = date.AddDays(1) }, CancellationToken.None);
        var archive = new FederatedResearchArchive(primary, [additional]);

        if (conflict)
        {
            Assert.ThrowsAsync<InvalidDataException>(() => archive.ReadWindowAsync(date, date.AddMonths(2), 100, CancellationToken.None));
            return;
        }
        var result = await archive.ReadWindowAsync(date, date.AddMonths(2), 1, CancellationToken.None);

        Assert.That(result.Documents.Single().Id, Is.EqualTo("shared"));
        Assert.That(result.Coverage.Available, Is.EqualTo(2));
        Assert.That(result.Coverage.Truncated, Is.True);
        Assert.That(result.Coverage.EmptyMonths, Is.EquivalentTo(new[] { "2020-02", "2020-03" }));
    }

    [Test]
    public async Task ReadWindowAsync_InjectedMacroAndEquityArchives_ReadsSelectedOwnersWithTemporalCutoff()
    {
        await using var database = SqliteTestDatabase.Create($"Federation/{Guid.NewGuid():N}");
        await using var macro = SqliteTestDatabase.Create(nameof(FederatedArchiveTests));
        await using var equity = SqliteTestDatabase.Create(nameof(FederatedArchiveTests));
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
        builder.Configuration["Research:Enabled"] = "false";
        builder.Configuration["DataHub:Enabled"] = "false";
        builder.Services.AddKeyedSingleton<IResearchArchive>(PersistenceDomain.Macro, new ResearchArchive(macro.ConnectionString));
        builder.Services.AddKeyedSingleton<IResearchArchive>(PersistenceDomain.Equity, new ResearchArchive(equity.ConnectionString));
        await new SqliteDocumentCollectionStore(macro.ConnectionString).InitializeAsync(CancellationToken.None);
        await new SqliteDocumentCollectionStore(equity.ConnectionString).InitializeAsync(CancellationToken.None);
        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();
        await HostApplicationInitializer.InitializeAsync(app);
        var date = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await app.Services.GetRequiredKeyedService<IResearchArchive>(PersistenceDomain.Macro)
            .SaveAsync(new("macro", "https://example.org/macro", "An archived central bank statement", "Publisher", date, date, date, "archive-capture"), CancellationToken.None);
        await app.Services.GetRequiredKeyedService<IResearchArchive>(PersistenceDomain.Equity)
            .SaveAsync(new("equity", "https://example.org/equity", "An archived corporate financial report", "Publisher", date, date, date, "archive-capture"), CancellationToken.None);
        await app.Services.GetRequiredKeyedService<IResearchArchive>(PersistenceDomain.Equity)
            .SaveAsync(new("future", "https://example.org/future", "A later corporate report unavailable at cutoff", "Publisher", date, date.AddDays(2), date.AddDays(2), "archive-capture"), CancellationToken.None);

        var result = await app.Services.GetRequiredService<IResearchArchive>()
            .ReadWindowAsync(date, date.AddDays(1), 100, CancellationToken.None);

        Assert.That(result.Documents.Select(document => document.Id), Is.EquivalentTo(new[] { "macro", "equity" }));
        Assert.That(result.Coverage.Available, Is.EqualTo(2));
    }
}
