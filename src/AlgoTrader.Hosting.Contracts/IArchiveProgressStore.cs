namespace AlgoTrader.HostV6;

public interface IArchiveProgressStore
{
    Task<ArchiveWork?> ClaimAsync(string key, CancellationToken cancellationToken);
    Task<ArchiveWork> AttachCaptureAsync(ArchiveWork work, string captureId, bool reset, CancellationToken cancellationToken);
    Task<ArchiveWork> AdvanceAsync(ArchiveWork work, int nextRow, int rejected, bool complete, CancellationToken cancellationToken);
    Task ReleaseAsync(ArchiveWork work, CancellationToken cancellationToken);
    Task<CrawlCapture?> ClaimCaptureAsync(string profile, string lease, CancellationToken cancellationToken);
    Task CompleteCaptureAsync(CrawlCapture capture, string profile, string lease, bool success, CancellationToken cancellationToken);
    Task AcknowledgeCaptureAsync(CrawlCapture capture, string profile, CancellationToken cancellationToken);
    Task RetryExhaustedCapturesAsync(string profile, CancellationToken cancellationToken);
    Task<int> CountExhaustedCapturesAsync(string profile, CancellationToken cancellationToken);
    Task<int> CountUnfinishedCapturesAsync(string profile, CancellationToken cancellationToken);
}
