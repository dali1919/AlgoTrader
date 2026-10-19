using AlgoTrader.Application;

namespace AlgoTrader.Tests.DataCertification.Tests;

internal sealed class SupplementFedSynchronizer(string secret) : IFedRssDocumentSynchronizer
{
    public Task<FedRssSyncReport> SynchronizeAsync(CancellationToken cancellationToken) =>
        Task.FromException<FedRssSyncReport>(new HttpRequestException("Authorization: Bearer " + secret));

    public Task<FedArchiveBackfillReport> BackfillArchivesAsync(int startYear, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
