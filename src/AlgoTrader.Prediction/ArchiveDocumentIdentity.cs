using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public sealed record ArchiveDocumentIdentity(string Id, DateTimeOffset FirstSeenAt, string Fingerprint, bool MetadataOnly)
{
    public static ArchiveDocumentIdentity Create(ResearchDocument document, string? contentHash = null)
    {
        var canonical = document with
        {
            PublishedAt = document.PublishedAt.ToUniversalTime(),
            FirstSeenAt = document.FirstSeenAt.ToUniversalTime(),
            Text = (contentHash ?? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document.Text)))).ToUpperInvariant(),
            RelatedSymbols = document.RelatedSymbols ?? [],
            Claims = document.Claims ?? []
        };
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical)));
        return new(document.Id, canonical.FirstSeenAt, fingerprint, document.Kind == "gdelt-metadata");
    }
}
