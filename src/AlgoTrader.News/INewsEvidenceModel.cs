namespace AlgoTrader.News;

public interface INewsEvidenceModel
{
    string Version
    {
        get;
    }
    bool RequiresQuota
    {
        get;
    }
    Task<string> ExtractAsync(NewsPassage[] untrustedPassages, CancellationToken cancellationToken);
}
