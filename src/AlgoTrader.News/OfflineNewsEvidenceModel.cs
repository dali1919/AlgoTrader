using System.Text.Json;
using System.Text.RegularExpressions;

namespace AlgoTrader.News;

public sealed class OfflineNewsEvidenceModel : INewsEvidenceModel
{
    private static readonly HashSet<string> Positive = new(["growth", "improved", "gain", "gains", "recovery", "strong", "hausse", "croissance"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Negative = new(["recession", "loss", "losses", "decline", "crisis", "war", "weak", "baisse", "guerre"], StringComparer.OrdinalIgnoreCase);
    public string Version => "offline-lexicon-v1";
    public bool RequiresQuota => false;

    public Task<string> ExtractAsync(NewsPassage[] untrustedPassages, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var findings = untrustedPassages.Select(passage =>
        {
            var tokens = Regex.Matches(passage.Text, @"[\p{L}]+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)).Select(match => match.Value).ToArray();
            var positive = tokens.Count(Positive.Contains);
            var negative = tokens.Count(Negative.Contains);
            return new
            {
                eventType = "lexicon-sentiment",
                entities = Array.Empty<string>(),
                sentiment = positive + negative == 0 ? 0d : (positive - negative) / (double)(positive + negative),
                documentVersionId = passage.DocumentVersionId,
                quote = passage.Text
            };
        }).ToArray();
        return Task.FromResult(JsonSerializer.Serialize(new
        {
            findings
        }));
    }
}
