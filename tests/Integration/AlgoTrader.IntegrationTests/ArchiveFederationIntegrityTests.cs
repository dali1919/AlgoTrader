using AlgoTrader.HostV6;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class ArchiveFederationIntegrityTests
{
    [TestCase("identical")]
    [TestCase("availability")]
    [TestCase("publication")]
    [TestCase("url")]
    [TestCase("publisher")]
    [TestCase("kind")]
    [TestCase("symbols")]
    [TestCase("claims")]
    public async Task ReadWindowAsync_DuplicateDocument_RejectsMetadataConflictsInEitherOwnerOrder(string field)
    {
        await using var first = SqliteTestDatabase.Create(nameof(ArchiveFederationIntegrityTests));
        await using var second = SqliteTestDatabase.Create(nameof(ArchiveFederationIntegrityTests));
        var primary = new ResearchArchive(first.ConnectionString);
        var additional = new ResearchArchive(second.ConnectionString);
        await primary.InitializeAsync(CancellationToken.None);
        await additional.InitializeAsync(CancellationToken.None);
        var at = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var snapshot = new DocumentSnapshot("shared", "https://example.org/report", "The archived central bank policy statement", "Publisher",
            at, at, at, "archive-capture", RelatedSymbols: ["SPY"], Claims: [new("rates", "up", "policy statement")]);
        var copy = snapshot with { RelatedSymbols = ["SPY"], Claims = [new("rates", "up", "policy statement")] };
        copy = field switch
        {
            "availability" => copy with { FirstAvailableAt = at.AddDays(1), CollectedAt = at.AddDays(1) },
            "publication" => copy with { PublishedAt = at.AddDays(-1) },
            "url" => copy with { SourceUrl = "https://example.org/other" },
            "publisher" => copy with { Publisher = "Other publisher" },
            "kind" => copy with { Kind = "news-title" },
            "symbols" => copy with { RelatedSymbols = ["QQQ"] },
            "claims" => copy with { Claims = [new("rates", "down", "policy statement")] },
            _ => copy
        };
        await primary.SaveAsync(snapshot, CancellationToken.None);
        await additional.SaveAsync(copy, CancellationToken.None);

        foreach (var archive in new[] { new FederatedResearchArchive(primary, [additional]), new FederatedResearchArchive(additional, [primary]) })
        {
            if (field == "identical")
            {
                var result = await archive.ReadWindowAsync(at, at.AddDays(2), 10, CancellationToken.None);
                Assert.That(result.Documents, Has.Length.EqualTo(1));
                Assert.That(result.Documents[0].RelatedSymbols, Is.EqualTo(snapshot.RelatedSymbols));
                Assert.That(result.Documents[0].Claims, Is.EqualTo(snapshot.Claims));
                Assert.That(await archive.ReadDocumentsAsync([snapshot.Id], CancellationToken.None), Has.Length.EqualTo(1));
            }
            else
            {
                Assert.ThrowsAsync<InvalidDataException>(() => archive.ReadWindowAsync(at, at.AddDays(2), 10, CancellationToken.None));
                Assert.ThrowsAsync<InvalidDataException>(() => archive.ReadDocumentsAsync([snapshot.Id], CancellationToken.None));
            }
        }
    }
}
