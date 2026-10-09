using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

public static class EvidenceVerifier
{
    public static EvidenceAssessment Assess(string topic, IEnumerable<EvidenceObservation> observations, IReadOnlyDictionary<string, string> sourceDocuments, DateTimeOffset asOf, int minIndependentSources = 2)
    {
        if (minIndependentSources < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(minIndependentSources));
        }

        var candidates = observations.Where(o => o.Topic == topic && o.FirstSeenAt <= asOf).ToArray();
        var valid = candidates.Where(o => Uri.TryCreate(o.Url, UriKind.Absolute, out var u) && u.Scheme == "https" && !string.IsNullOrWhiteSpace(o.Quote) && sourceDocuments.TryGetValue(o.DocumentId, out var content) && content.Contains(o.Quote, StringComparison.Ordinal)).ToArray();
        // Independence is approximated by registrable domain; this is a conservative heuristic, not proof.
        static string Domain(string url)
        {
            var parts = new Uri(url).DnsSafeHost.Split('.');
            return parts.Length < 2 ? new Uri(url).DnsSafeHost : string.Join('.', parts.TakeLast(2));
        }

        var sources = valid.Select(x => Domain(x.Url)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var hasPrimary = valid.Any(x => x.PrimarySource);
        var directions = valid.Select(x => x.Direction.Trim().ToLowerInvariant()).Where(x => x.Length > 0).Distinct().ToArray();
        var warnings = new List<string>();
        if (sources < minIndependentSources)
        {
            warnings.Add("Insufficient independent domains");
        }

        if (!hasPrimary)
        {
            warnings.Add("No primary source");
        }

        if (directions.Length > 1)
        {
            warnings.Add("Contradictory directions; manual review required");
        }

        if (valid.Length != candidates.Length)
        {
            warnings.Add("Some evidence quotes could not be verified");
        }

        return new(topic, sources, hasPrimary, warnings.Count == 0, valid.Select(x => x.DocumentId).Distinct().ToArray(), warnings.ToArray());
    }
}
