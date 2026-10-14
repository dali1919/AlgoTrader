namespace AlgoTrader.News;

public sealed class OfflineNewsEvidenceModel : INewsEvidenceModel
{
    public string Version => "offline-lexicon-v1";
    public bool RequiresQuota => false;
    public Task<string> ExtractAsync(NewsPassage[] untrustedPassages, CancellationToken cancellationToken) => throw new NotSupportedException("RED: offline evidence model not implemented.");
}
