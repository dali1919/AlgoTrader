namespace AlgoTrader.Application;

/// <summary>
/// Synchronizes Federal Reserve RSS documents and backfills historical archive indexes.
/// </summary>
public interface IFedRssDocumentSynchronizer
{
    Task<FedRssSyncReport> SynchronizeAsync(CancellationToken cancellationToken);

    Task<FedArchiveBackfillReport> BackfillArchivesAsync(
        int startYear,
        CancellationToken cancellationToken);
}
