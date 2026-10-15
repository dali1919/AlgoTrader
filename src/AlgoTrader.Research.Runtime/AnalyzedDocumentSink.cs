using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public sealed class AnalyzedDocumentSink(IResearchArchive archive) : IAnalyzedDocumentSink
{
    public async Task SaveAsync(SourceDocument document, string modelVersion, string json, CancellationToken cancellationToken)
    {
        using var parsed = JsonDocument.Parse(json);
        var claims = parsed.RootElement.GetProperty("observations").EnumerateArray().Select(o => new EvidenceClaim(o.GetProperty("topic").GetString()!, o.GetProperty("direction").GetString()!, o.GetProperty("evidence").GetString()!, o.GetProperty("status").GetString()!)).ToArray();
        // Analysis becomes available now. Never backdate a modern LLM extraction into historical evidence.
        // Stable snapshot id includes the output; repeat delivery is idempotent in the archive.
        var id = "ai:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document.Id + modelVersion + json)));
        await archive.SaveAnalyzedAsync(id, document, claims, cancellationToken);
    }
}
