using AlgoTrader.News;

namespace AlgoTrader.IntegrationTests;

public sealed class TestNewsEvidenceModel(bool malformed = false) : INewsEvidenceModel
{
    public int Calls { get; private set; }
    public string Version => malformed ? "test-model-malformed-v1" : "test-model-v1";
    public bool RequiresQuota => true;

    public async Task<string> ExtractAsync(NewsPassage[] untrustedPassages, CancellationToken cancellationToken)
    {
        Calls++;
        return malformed ? "{\"tools\":[\"order\"]}" : await new OfflineNewsEvidenceModel().ExtractAsync(untrustedPassages, cancellationToken);
    }
}
