using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class SqliteStoreIntegrationTests
{
    [Test]
    public async Task SaveDocumentAsync_PersistsAndDeduplicatesSqliteRows()
    {
        await using var database = SqliteTestDatabase.Create();
        var store = new SqliteStore(database.DatabasePath);
        await store.InitializeAsync(CancellationToken.None);

        var document = new SourceDocument(
            "doc-001",
            "macro-policy",
            "Policy decision",
            "https://example.org/policy",
            "The committee maintained the policy rate.",
            new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero),
            "ABC123");

        var firstSave = await store.SaveDocumentAsync(document, CancellationToken.None);
        var duplicateSave = await store.SaveDocumentAsync(document, CancellationToken.None);
        var persisted = await store.FindDocumentAsync(document.Id, CancellationToken.None);
        var latest = await store.LatestDocumentsAsync(10, CancellationToken.None);

        Assert.That(firstSave, Is.True);
        Assert.That(duplicateSave, Is.False);
        Assert.That(persisted, Is.EqualTo(document));
        Assert.That(latest, Has.Count.EqualTo(1));
        Assert.That(latest[0].Id, Is.EqualTo(document.Id));
    }

    [Test]
    public async Task ReserveAsync_EnforcesDailyBudgetAndPersistsSettlement()
    {
        await using var database = SqliteTestDatabase.Create();
        var store = new SqliteStore(database.DatabasePath)
        {
            MonthlyLimitUsd = 10m,
            DailyLimitUsd = 1m
        };
        await store.InitializeAsync(CancellationToken.None);

        var reservationId = await store.ReserveAsync("document-analysis", 0.75m, CancellationToken.None);
        var rejectedReservation = await store.ReserveAsync("document-analysis", 0.40m, CancellationToken.None);

        Assert.That(reservationId, Is.Not.Null);
        Assert.That(rejectedReservation, Is.Null);

        await store.SettleAsync(reservationId!, 0.50m, CancellationToken.None);
        var status = await store.GetStatusAsync(CancellationToken.None);

        Assert.That(status.SpentDayUsd, Is.EqualTo(0.50m));
        Assert.That(status.ReservedDayUsd, Is.Zero);
    }

    [Test]
    public async Task SaveSignalAsync_PersistsAndCanBeQueriedByDocumentAndModel()
    {
        await using var database = SqliteTestDatabase.Create();
        var store = new SqliteStore(database.DatabasePath);
        await store.InitializeAsync(CancellationToken.None);
        var signal = new SignalRecord(
            "signal-001",
            "doc-001",
            "model-v1",
            """{"direction":"up","confidence":0.72}""",
            new DateTimeOffset(2026, 10, 12, 9, 30, 0, TimeSpan.Zero));

        await store.SaveSignalAsync(signal, CancellationToken.None);

        Assert.That(await store.HasSignalAsync("doc-001", "model-v1", CancellationToken.None), Is.True);
        Assert.That(await store.HasSignalAsync("doc-001", "model-v2", CancellationToken.None), Is.False);
        Assert.That(await store.LatestSignalsAsync(10, CancellationToken.None), Is.EqualTo(new[] { signal }));
    }
}