using AlgoTrader.Application.Ports;
using AlgoTrader.Host;
using AlgoTrader.HostV6;
using AlgoTrader.Persistence;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class RemainingSqlAbstractionTests
{
    [Test]
    public async Task ReadTextAsync_SelectedMacroScope_ReadsFullTextAndRejectsCrossOwnerConflict()
    {
        await using var database = SqliteTestDatabase.Create($"SelectedContent/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create(nameof(RemainingSqlAbstractionTests));
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
        builder.Services.AddKeyedSingleton<IDocumentCollectionStore>(PersistenceDomain.Macro, new SqliteDocumentCollectionStore(selected.ConnectionString));
        builder.Services.AddKeyedSingleton<IResearchArchive>(PersistenceDomain.Macro, new ResearchArchive(selected.ConnectionString));
        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();
        await HostApplicationInitializer.InitializeAsync(app);
        var date = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var snapshot = new DocumentSnapshot("selected-text", "https://example.org/report", "The full selected central bank statement", "Publisher", date, date, date, "archive-capture");
        await app.Services.GetRequiredKeyedService<IResearchArchive>(PersistenceDomain.Macro).SaveAsync(snapshot, CancellationToken.None);
        var reader = app.Services.GetRequiredService<IDocumentContentReader>();

        Assert.That(await reader.ReadTextAsync(snapshot.Id, CancellationToken.None), Is.EqualTo(snapshot.Text));
        Assert.That((await reader.GetDescriptorAsync(snapshot.Id, CancellationToken.None)).ContentHash, Is.Not.Empty);
        await using var stream = await reader.OpenFullTextUtf8Async(snapshot.Id, CancellationToken.None);
        using var text = new StreamReader(stream);
        Assert.That(await text.ReadToEndAsync(), Is.EqualTo(snapshot.Text));
        Assert.ThrowsAsync<KeyNotFoundException>(() => reader.GetDescriptorAsync("absent", CancellationToken.None));
        Assert.That(await app.Services.GetRequiredService<IDocumentManifestReader>().ReadManifestAsync("absent", CancellationToken.None), Is.Null);
        await app.Services.GetRequiredKeyedService<IResearchArchive>(PersistenceDomain.News)
            .SaveAsync(snapshot with { Text = "A different conflicting retained statement" }, CancellationToken.None);
        Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadTextAsync(snapshot.Id, CancellationToken.None));
    }

    [Test]
    public async Task RegisterAsync_ExplicitPersistencePorts_PreservesAllSelectedOwners()
    {
        await using var database = SqliteTestDatabase.Create($"SelectedPorts/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create(nameof(RemainingSqlAbstractionTests));
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
        var ports = new Dictionary<Type, object>
        {
            [typeof(IInstrumentCatalogStore)] = new SqliteInstrumentCatalogStore(selected.ConnectionString),
            [typeof(ITradingCalendarStore)] = new SqliteTradingCalendarStore(selected.ConnectionString),
            [typeof(ITrainingDatasetStore)] = new SqliteTrainingDatasetStore(selected.ConnectionString),
            [typeof(IDocumentEvidenceResolver)] = new SpecialistDocumentEvidenceResolver([selected.ConnectionString]),
            [typeof(IEventEvidenceStore)] = new SqliteEventEvidenceStore(selected.ConnectionString),
            [typeof(IDocumentContentReader)] = new VerifiedDocumentContentReader(selected.ConnectionString),
            [typeof(IDocumentManifestReader)] = new SqliteDocumentManifestReader(selected.ConnectionString),
            [typeof(IAgentContractStore)] = new SqliteAgentContractStore(selected.ConnectionString),
            [typeof(IInputSnapshotStore)] = new SqliteInputSnapshotStore(selected.ConnectionString)
        };
        foreach (var (contract, implementation) in ports)
        {
            builder.Services.AddSingleton(contract, implementation);
        }

        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();

        Assert.Multiple(() =>
        {
            foreach (var (contract, implementation) in ports)
            {
                Assert.That(app.Services.GetRequiredService(contract), Is.SameAs(implementation), contract.Name);
            }
        });
    }

    [Test]
    public void OutboxDispatcher_RuntimeAssembly_DoesNotDependOnSqliteAdapter()
    {
        Assert.That(typeof(OutboxDispatcher).Assembly.GetName().Name, Does.Not.Contain(".Sqlite"));
    }
}
