using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class SharedDocumentVerifierTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task VerifyAsync_SharedDocumentOwner_VerifiesEachInputOnceAndRetainsIntegrityChecks(bool aliased)
    {
        await using var database = SqliteTestDatabase.Create(nameof(SharedDocumentVerifierTests));
        var document = await DocumentSourceFixture.SeedAsync(database.ConnectionString, DateTimeOffset.UtcNow.AddDays(-1));
        var collection = new SqliteDocumentCollectionStore(database.ConnectionString);
        var owner = new CanonicalInputVerifier(collection.InputVerifier);
        var scope = new DocumentVerificationScope(collection.Sources, owner);
        var verifier = new SelectedAnalysisInputVerifier(new Dictionary<string, IAnalysisInputVerifier>(), aliased ? [scope, scope] : [scope]);
        var input = new AnalysisDataReference("document", document.VersionId, document.ContentHash, document.AvailableAtUtc);
        var context = new AnalysisContext("shared-owner", DateTimeOffset.UtcNow, 5, "days", "StrictObservedAsOf", "native-source-v1",
            ["policy"], [input], "test-v1", new string('A', 64));

        await verifier.VerifyAsync(context, CancellationToken.None);

        Assert.That(owner.Calls, Is.EqualTo(1));
        Assert.That(owner.InputCount, Is.EqualTo(1));
        Assert.ThrowsAsync<ArgumentException>(() => verifier.VerifyAsync(context with { Inputs = [input with { ContentHash = new string('B', 64) }] }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => verifier.VerifyAsync(context with { AsOfUtc = document.AvailableAtUtc.AddTicks(-1) }, CancellationToken.None));
        Assert.CatchAsync<OperationCanceledException>(() => verifier.VerifyAsync(context, new CancellationToken(true)));
    }
}
