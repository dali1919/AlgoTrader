using System.Text.RegularExpressions;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public sealed class DocumentPreFilter(DocumentFilterOptions options)
{
    public FilterDecision Evaluate(SourceDocument document)
    {
        if (!Uri.TryCreate(document.Url, UriKind.Absolute, out var uri) || uri.Scheme != "https")
        {
            return new(false, "invalid-url", null);
        }

        if (options.ExplorationPercent is < 0 or > 20 || options.MinimumCharacters < 1 || options.MaximumCharacters < options.MinimumCharacters || options.MaximumCharacters > 100000 || options.MinimumRelevantTerms < 0 || options.MinimumRelevantTerms > 50)
        {
            throw new InvalidOperationException("Invalid DocumentFilter settings");
        }

        var cleaned = HtmlTextExtractor.ExtractText(document.Text);
        if (cleaned.Length < options.MinimumCharacters)
        {
            return new(false, "too-short", null);
        }

        var normalized = (document.Title + " " + cleaned).ToLowerInvariant();
        int matches = options.RelevantTerms.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Count(term => Regex.IsMatch(normalized, @"(?<![\p{L}\p{N}])" + Regex.Escape(term.ToLowerInvariant()) + @"(?![\p{L}\p{N}])", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(150)));
        var sample = ContentFingerprint.GetBucket(cleaned, 100) < options.ExplorationPercent;
        if (matches < options.MinimumRelevantTerms && !sample)
        {
            return new(false, "not-financially-relevant", null);
        }

        var truncated = cleaned[..Math.Min(cleaned.Length, options.MaximumCharacters)];
        var digest = ContentFingerprint.ComputeSha256Hex(cleaned);
        return new(true, matches < options.MinimumRelevantTerms ? "exploration-sample" : "accepted", document with
        {
            Text = truncated,
            Sha256 = digest
        });
    }
}
