using AlgoTrader.HostV6;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class ArchiveFederationSamplingTests
{
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(10)]
    public async Task ReadWindowAsync_PartitionedMonthlyDocuments_MatchesSingleStoreSamplingAndCoverage(int limit)
    {
        await using var first = SqliteTestDatabase.Create(nameof(ArchiveFederationSamplingTests));
        await using var second = SqliteTestDatabase.Create(nameof(ArchiveFederationSamplingTests));
        await using var combined = SqliteTestDatabase.Create(nameof(ArchiveFederationSamplingTests));
        var primary = new ResearchArchive(first.ConnectionString);
        var additional = new ResearchArchive(second.ConnectionString);
        var single = new ResearchArchive(combined.ConnectionString);
        foreach (var archive in new[] { primary, additional, single })
        {
            await archive.InitializeAsync(CancellationToken.None);
        }
        var at = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        foreach (var (id, date, owner) in new[]
        {
            ("jan-a", at, primary), ("feb-a", at.AddMonths(1), primary),
            ("jan-b", at.AddDays(1), additional), ("feb-b", at.AddMonths(1).AddDays(1), additional)
        })
        {
            var snapshot = new DocumentSnapshot(id, "https://example.org/report", "An archived central bank statement", "Publisher",
                date, date, date, "archive-capture");
            await owner.SaveAsync(snapshot, CancellationToken.None);
            await single.SaveAsync(snapshot, CancellationToken.None);
        }
        var end = at.AddMonths(2).AddTicks(-1);
        var expected = await single.ReadWindowAsync(at, end, limit, CancellationToken.None);

        foreach (var archive in new[] { new FederatedResearchArchive(primary, [additional]), new FederatedResearchArchive(additional, [primary]) })
        {
            var actual = await archive.ReadWindowAsync(at, end, limit, CancellationToken.None);

            Assert.That(actual.Documents.Select(document => document.Id), Is.EqualTo(expected.Documents.Select(document => document.Id)));
            Assert.That(actual.Coverage.Available, Is.EqualTo(expected.Coverage.Available));
            Assert.That(actual.Coverage.Selected, Is.EqualTo(expected.Coverage.Selected));
            Assert.That(actual.Coverage.EmptyMonths, Is.EqualTo(expected.Coverage.EmptyMonths));
            Assert.That(actual.Coverage.Truncated, Is.EqualTo(expected.Coverage.Truncated));
        }
    }
}
