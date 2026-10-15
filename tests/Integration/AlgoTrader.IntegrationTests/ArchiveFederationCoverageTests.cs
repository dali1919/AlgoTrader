using AlgoTrader.HostV6;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class ArchiveFederationCoverageTests
{
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task ReadWindowAsync_TruncatedDuplicateOwners_CountsUniqueEligibleAndExcludedIdentities(int limit)
    {
        await using var first = SqliteTestDatabase.Create(nameof(ArchiveFederationCoverageTests));
        await using var second = SqliteTestDatabase.Create(nameof(ArchiveFederationCoverageTests));
        var primary = new ResearchArchive(first.ConnectionString);
        var additional = new ResearchArchive(second.ConnectionString);
        var at = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        foreach (var archive in new[] { primary, additional })
        {
            await archive.InitializeAsync(CancellationToken.None);
            foreach (var id in new[] { "first", "second" })
            {
                await archive.SaveAsync(new(id, "https://example.org/report", "The archived central bank policy statement", "Publisher",
                    at, at, at, "archive-capture"), CancellationToken.None);
            }
            await archive.SaveAsync(new("metadata", "https://example.org/event", "GDELT event metadata", "Publisher",
                at, at, at, "archive-capture", Kind: "gdelt-metadata"), CancellationToken.None);
        }

        foreach (var archive in new[] { new FederatedResearchArchive(primary, [additional]), new FederatedResearchArchive(additional, [primary]) })
        {
            var result = await archive.ReadWindowAsync(at, at.AddDays(1), limit, CancellationToken.None);

            Assert.That(result.Coverage.Available, Is.EqualTo(2));
            Assert.That(result.Coverage.Selected, Is.EqualTo(Math.Min(limit, 2)));
            Assert.That(result.Coverage.MetadataExcluded, Is.EqualTo(1));
            Assert.That(result.Coverage.Truncated, Is.EqualTo(limit < 2));
            Assert.That(result.Documents.Select(document => document.Id), Is.EqualTo(new[] { "first", "second" }.Take(limit)));
        }
    }

    [Test]
    public async Task ReadWindowAsync_ConflictBeyondSelectedPage_RejectsHiddenConflict()
    {
        await using var first = SqliteTestDatabase.Create(nameof(ArchiveFederationCoverageTests));
        await using var second = SqliteTestDatabase.Create(nameof(ArchiveFederationCoverageTests));
        var primary = new ResearchArchive(first.ConnectionString);
        var additional = new ResearchArchive(second.ConnectionString);
        var at = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        foreach (var archive in new[] { primary, additional })
        {
            await archive.InitializeAsync(CancellationToken.None);
            await archive.SaveAsync(new("first", "https://example.org/report", "The archived central bank policy statement", "Publisher",
                at, at, at, "archive-capture"), CancellationToken.None);
            await archive.SaveAsync(new("hidden", "https://example.org/report", "The archived central bank policy statement",
                ReferenceEquals(archive, primary) ? "Publisher" : "Conflicting publisher",
                at.AddDays(1), at.AddDays(1), at.AddDays(1), "archive-capture"), CancellationToken.None);
        }

        foreach (var archive in new[] { new FederatedResearchArchive(primary, [additional]), new FederatedResearchArchive(additional, [primary]) })
        {
            Assert.ThrowsAsync<InvalidDataException>(() => archive.ReadWindowAsync(at, at.AddDays(2), 1, CancellationToken.None));
        }
    }
}
