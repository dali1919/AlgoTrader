using AlgoTrader.Infrastructure;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class DocumentSourceConflictTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task GetDocumentAsync_ProviderFallback_UsesSameConflictPolicy(bool conflict)
    {
        await using var database = SqliteTestDatabase.Create($"DocumentConflict/{Guid.NewGuid():N}");
        var options = SpecialistDatabaseOptions.Create(Path.GetDirectoryName(database.DatabasePath)!);
        var provider = new SqliteSpecialistPersistenceProvider(options);
        foreach (var domain in new[] { PersistenceDomain.News, PersistenceDomain.Macro, PersistenceDomain.Equity })
        {
            await provider.Resolve<IDocumentCollectionStore>(domain).InitializeAsync(CancellationToken.None);
        }
        var at = DateTimeOffset.UtcNow.AddDays(-2);
        var document = await DocumentSourceFixture.SeedAsync(options.Connection(PersistenceDomain.News), at);
        await DocumentSourceFixture.SeedAsync(options.Connection(PersistenceDomain.Equity), conflict ? at.AddDays(1) : at);
        var reader = new SpecialistSourceRouter(provider);

        if (conflict)
        {
            Assert.ThrowsAsync<InvalidDataException>(() => reader.GetDocumentAsync(document.VersionId, CancellationToken.None));
        }
        else
        {
            Assert.That(await reader.GetDocumentAsync(document.VersionId, CancellationToken.None), Is.EqualTo(document));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task GetDocumentAsync_DuplicateVersion_RejectsConflictingAvailabilityInEitherReaderOrder(bool conflict)
    {
        await using var first = SqliteTestDatabase.Create(nameof(DocumentSourceConflictTests));
        await using var second = SqliteTestDatabase.Create(nameof(DocumentSourceConflictTests));
        var at = DateTimeOffset.UtcNow.AddDays(-2);
        var document = await DocumentSourceFixture.SeedAsync(first.ConnectionString, at);
        var other = await DocumentSourceFixture.SeedAsync(second.ConnectionString, conflict ? at.AddDays(1) : at);
        Assert.That(other.VersionId, Is.EqualTo(document.VersionId));
        var left = new SqliteDocumentSourceReader(first.ConnectionString);
        var right = new SqliteDocumentSourceReader(second.ConnectionString);
        var forward = new FederatedDocumentSourceReader([left, right]);
        var reverse = new FederatedDocumentSourceReader([right, left]);

        if (conflict)
        {
            Assert.ThrowsAsync<InvalidDataException>(() => forward.GetDocumentAsync(document.VersionId, CancellationToken.None));
            Assert.ThrowsAsync<InvalidDataException>(() => reverse.GetDocumentAsync(document.VersionId, CancellationToken.None));
        }
        else
        {
            Assert.That(await forward.GetDocumentAsync(document.VersionId, CancellationToken.None), Is.EqualTo(document));
            Assert.That(await reverse.GetDocumentAsync(document.VersionId, CancellationToken.None), Is.EqualTo(document));
        }
    }
}
