using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class ArchiveIdentityPortTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task ReadWindowAsync_StorageChangesAfterIndex_RejectsChangedOrMissingSelectedContent(bool delete)
    {
        await using var database = SqliteTestDatabase.Create(nameof(ArchiveIdentityPortTests));
        var at = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        await archive.SaveAsync(new("changing", "https://example.org/report", "A retained central bank report", "Publisher",
            at, at, at, "archive-capture"), CancellationToken.None);
        var intercepted = new ArchiveReadInterceptor(archive, async () =>
        {
            await using var db = await database.OpenConnectionAsync();
            await using var command = db.CreateCommand();
            command.CommandText = delete ? "DELETE FROM document_snapshots WHERE id='changing'"
                : "UPDATE document_snapshots SET publisher='Changed publisher' WHERE id='changing'";
            await command.ExecuteNonQueryAsync();
        });
        var federated = new FederatedResearchArchive(intercepted, []);

        Assert.ThrowsAsync<InvalidDataException>(() => federated.ReadWindowAsync(at, at, 1, CancellationToken.None));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReadWindowAsync_IndexedInlineOrExternalContent_HydratesOnlySelectedTextAndPreservesExactCutoff(bool external)
    {
        await using var database = SqliteTestDatabase.Create(nameof(ArchiveIdentityPortTests));
        var at = new DateTimeOffset(2020, 2, 1, 1, 0, 0, TimeSpan.FromHours(2));
        var options = new DocumentTextStorageOptions { EnableExternalTextWrites = external, ExternalTextThresholdBytes = 1 };
        var source = await DocumentSourceFixture.SeedAsync(database.ConnectionString, at, options);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var identities = new List<ArchiveDocumentIdentity>();
        await foreach (var identity in archive.ReadIdentitiesAsync(at.AddDays(-1), at, CancellationToken.None))
        {
            identities.Add(identity);
        }
        var exact = await archive.ReadDocumentsAsync(["absent", source.VersionId, "x'); DROP TABLE document_snapshots; --"], CancellationToken.None);

        Assert.That(exact, Has.Length.EqualTo(1));
        Assert.That(exact[0].Text, Is.EqualTo(source.Text));
        Assert.That(identities.Single(), Is.EqualTo(ArchiveDocumentIdentity.Create(exact[0])));
        var nested = new FederatedResearchArchive(new FederatedResearchArchive(archive, [archive]), [archive]);
        Assert.That((await nested.ReadWindowAsync(at.AddDays(-1), at.AddTicks(-1), 10, CancellationToken.None)).Documents, Is.Empty);
        Assert.That((await nested.ReadWindowAsync(at, at, 10, CancellationToken.None)).Documents.Single().Id, Is.EqualTo(source.VersionId));
        Assert.That((await nested.ReadDocumentsAsync(["absent", source.VersionId], CancellationToken.None)).Single().Text, Is.EqualTo(source.Text));
        var nestedIdentities = new List<ArchiveDocumentIdentity>();
        await foreach (var identity in nested.ReadIdentitiesAsync(at, at, CancellationToken.None))
        {
            nestedIdentities.Add(identity);
        }
        Assert.That(nestedIdentities, Is.EqualTo(identities));
        await archive.SaveAsync(new("small", "https://example.org/small", "Small report", "Publisher",
            at.AddDays(-1), at.AddDays(-1), at.AddDays(-1), "archive-capture"), CancellationToken.None);
        var limited = new ResearchArchive(database.ConnectionString, new ContentStorageOptions { MaximumMaterializedBytes = 16 });
        var federated = new FederatedResearchArchive(limited, []);
        var sampled = await federated.ReadWindowAsync(at.AddDays(-1), at, 1, CancellationToken.None);
        Assert.That(sampled.Documents.Single().Id, Is.EqualTo("small"));
        Assert.That(sampled.Coverage.Available, Is.EqualTo(2));
        Assert.That(sampled.Coverage.Truncated, Is.True);
        Assert.ThrowsAsync<ContentReadLimitExceededException>(() => federated.ReadWindowAsync(at.AddDays(-1), at, 2, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => archive.ReadDocumentsAsync([source.VersionId, source.VersionId], CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => nested.ReadDocumentsAsync([" "], CancellationToken.None));
        Assert.That(await archive.ReadDocumentsAsync([], CancellationToken.None), Is.Empty);
        Assert.CatchAsync<OperationCanceledException>(() => federated.ReadWindowAsync(at, at, 1, new CancellationToken(true)));
        Assert.CatchAsync<OperationCanceledException>(() => archive.ReadDocumentsAsync([source.VersionId], new CancellationToken(true)));
    }
}
