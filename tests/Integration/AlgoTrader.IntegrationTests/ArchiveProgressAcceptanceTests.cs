using AlgoTrader.HostV6;
using AlgoTrader.Testing;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class ArchiveProgressAcceptanceTests
{
    [Test]
    public async Task ClaimAsync_SeparateWorkers_ResumesCommittedProgressAndRejectsStaleOwners()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ArchiveProgressAcceptanceTests));
        var store = new SqliteArchiveProgressStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var first = (await store.ClaimAsync("gdelt-day", CancellationToken.None))!;
        Assert.That(await new SqliteArchiveProgressStore(database.ConnectionString).ClaimAsync("gdelt-day", CancellationToken.None), Is.Null);
        first = await store.AttachCaptureAsync(first, "capture-1", true, CancellationToken.None);
        var stale = first;
        first = await store.AdvanceAsync(first, 3, 1, false, CancellationToken.None);
        Assert.ThrowsAsync<InvalidOperationException>(() => store.AdvanceAsync(stale, 1, 0, false, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => store.AdvanceAsync(first, 2, 1, false, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => store.AdvanceAsync(first, 3, 0, false, CancellationToken.None));
        await store.ReleaseAsync(first, CancellationToken.None);

        var resumed = (await new SqliteArchiveProgressStore(database.ConnectionString).ClaimAsync("gdelt-day", CancellationToken.None))!;

        Assert.That(resumed.CaptureId, Is.EqualTo("capture-1"));
        Assert.That(resumed.NextRow, Is.EqualTo(3));
        Assert.That(resumed.Rejected, Is.EqualTo(1));
        Assert.ThrowsAsync<InvalidOperationException>(() => store.AdvanceAsync(first, 4, 1, false, CancellationToken.None));
        resumed = await store.AttachCaptureAsync(resumed, "capture-2", false, CancellationToken.None);
        Assert.That(resumed.NextRow, Is.EqualTo(3));
        resumed = await store.AdvanceAsync(resumed, 4, 1, true, CancellationToken.None);
        resumed = await store.AttachCaptureAsync(resumed, "changed-archive", true, CancellationToken.None);
        Assert.That(resumed.NextRow, Is.Zero);
        Assert.That(resumed.Rejected, Is.Zero);
        Assert.That(resumed.Complete, Is.False);
    }

    [Test]
    public async Task ClaimAsync_ExpiredWorkerLease_IsReclaimedWithoutLosingCursor()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ArchiveProgressAcceptanceTests));
        var store = new SqliteArchiveProgressStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var first = (await store.ClaimAsync("interrupted", CancellationToken.None))!;
        first = await store.AdvanceAsync(first, 12, 2, false, CancellationToken.None);
        await ExecuteAsync(database, "UPDATE archive_progress SET lease_until=0");

        var replacement = (await store.ClaimAsync("interrupted", CancellationToken.None))!;

        Assert.That(replacement.NextRow, Is.EqualTo(12));
        Assert.That(replacement.Rejected, Is.EqualTo(2));
        Assert.That(replacement.Lease, Is.Not.EqualTo(first.Lease));
        Assert.ThrowsAsync<InvalidOperationException>(() => store.AdvanceAsync(first, 13, 2, false, CancellationToken.None));
        await store.ReleaseAsync(first, CancellationToken.None);
        Assert.That(await store.ClaimAsync("interrupted", CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task ClaimCaptureAsync_FailedHeadAndConcurrentWorkers_AdvancesQueueAndBoundsRetries()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ArchiveProgressAcceptanceTests));
        await new SqliteDocumentCollectionStore(database.ConnectionString).InitializeAsync(CancellationToken.None);
        await ExecuteAsync(database, """
            INSERT INTO commoncrawl_captures VALUES('https://example.org/1','CC-MAIN-2020','2020-01-01T00:00:00.0000000+00:00','digest','crawl-data/one.warc.gz',0,100);
            INSERT INTO commoncrawl_captures VALUES('https://example.org/2','CC-MAIN-2020','2020-01-02T00:00:00.0000000+00:00','digest','crawl-data/two.warc.gz',0,100);
            """);
        var store = new SqliteArchiveProgressStore(database.ConnectionString);
        var first = (await store.ClaimCaptureAsync("profile", "worker-1", CancellationToken.None))!;
        var second = (await new SqliteArchiveProgressStore(database.ConnectionString).ClaimCaptureAsync("profile", "worker-2", CancellationToken.None))!;
        Assert.That(first.Url, Is.Not.EqualTo(second.Url));
        Assert.That(await store.ClaimCaptureAsync("profile", "worker-3", CancellationToken.None), Is.Null);
        Assert.ThrowsAsync<InvalidOperationException>(() => store.CompleteCaptureAsync(second, "profile", "wrong-worker", true, CancellationToken.None));
        await store.CompleteCaptureAsync(first, "profile", "worker-1", false, CancellationToken.None);
        await store.CompleteCaptureAsync(second, "profile", "worker-2", true, CancellationToken.None);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await ExecuteAsync(database, "UPDATE crawl_extraction_work SET lease_until=0 WHERE complete=0");
            var retry = (await store.ClaimCaptureAsync("profile", "retry", CancellationToken.None))!;
            Assert.That(retry.Url, Is.EqualTo(first.Url));
            await store.CompleteCaptureAsync(retry, "profile", "retry", false, CancellationToken.None);
        }
        await ExecuteAsync(database, "UPDATE crawl_extraction_work SET lease_until=0 WHERE complete=0");

        Assert.That(await store.ClaimCaptureAsync("profile", "exhausted", CancellationToken.None), Is.Null);
        Assert.That(await store.CountUnfinishedCapturesAsync("profile", CancellationToken.None), Is.EqualTo(1));
        Assert.That(await store.CountExhaustedCapturesAsync("profile", CancellationToken.None), Is.EqualTo(1));
        await store.RetryExhaustedCapturesAsync("profile", CancellationToken.None);
        var reset = (await store.ClaimCaptureAsync("profile", "manual-retry", CancellationToken.None))!;
        Assert.That(reset.Url, Is.EqualTo(first.Url));
        await store.CompleteCaptureAsync(reset, "profile", "manual-retry", true, CancellationToken.None);
        Assert.That(await store.CountUnfinishedCapturesAsync("profile", CancellationToken.None), Is.Zero);
        var newProfile = await store.ClaimCaptureAsync("new-extractor", "new-worker", CancellationToken.None);
        Assert.That(newProfile, Is.Not.Null, "An extractor upgrade must have its own durable work identity");
    }

    private static async Task ExecuteAsync(SqliteTestDatabase database, string sql)
    {
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
