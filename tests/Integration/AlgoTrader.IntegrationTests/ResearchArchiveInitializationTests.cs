using AlgoTrader.HostV6;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class ResearchArchiveInitializationTests
{
    [Test]
    public async Task InitializeAsync_IndependentArchive_SupportsEmptyReadsWritesAndRestartWithoutCollectionInitialization()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ResearchArchiveInitializationTests));
        var date = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);

        var empty = await archive.ReadWindowAsync(date, date.AddDays(1), 10, CancellationToken.None);

        Assert.That(empty.Documents, Is.Empty);
        Assert.That(empty.Coverage.Available, Is.Zero);
        var snapshot = new DocumentSnapshot("independent", "https://example.org/report", "An independently retained central bank report", "Publisher", date, date, date, "archive-capture");
        await archive.SaveAsync(snapshot, CancellationToken.None);
        archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var retained = await archive.ReadWindowAsync(date, date.AddDays(1), 10, CancellationToken.None);
        Assert.That(retained.Documents.Single().Id, Is.EqualTo(snapshot.Id));
        Assert.That(retained.Documents.Single().Text, Is.EqualTo(snapshot.Text));
        Assert.That(retained.Coverage.Available, Is.EqualTo(1));
        Assert.CatchAsync<OperationCanceledException>(() => archive.InitializeAsync(new CancellationToken(true)));
    }
}
