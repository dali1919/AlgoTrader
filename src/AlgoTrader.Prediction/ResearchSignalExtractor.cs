using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public static class ResearchSignalExtractor
{
    private static readonly HashSet<string> _stop = new(StringComparer.Ordinal)
    {
        "about",
        "after",
        "again",
        "against",
        "also",
        "been",
        "before",
        "being",
        "between",
        "could",
        "from",
        "have",
        "into",
        "more",
        "most",
        "over",
        "that",
        "their",
        "there",
        "these",
        "this",
        "those",
        "through",
        "under",
        "until",
        "were",
        "what",
        "when",
        "where",
        "which",
        "while",
        "with",
        "would",
        "will",
        "your",
        "than",
        "then",
        "they",
        "them",
        "pour",
        "dans",
        "avec",
        "mais",
        "sont",
        "plus",
        "cette",
        "comme",
        "leurs",
        "apres",
        "avant",
        "entre",
        "nous",
        "vous",
        "dont",
        "elle",
        "elles",
        "ainsi",
        "tout",
        "tous",
        "sans",
        "chez",
        "fait",
        "fois",
        "parce",
        "sur",
        "une",
        "des",
        "les",
        "aux",
        "est",
        "the",
        "and",
        "for",
        "not",
        "are",
        "was",
        "has",
        "had",
        "its",
        "our",
        "his",
        "her",
        "can",
        "may",
        "une",
        "par",
        "qui",
        "que",
        "pas",
        "ces",
        "ses"
    };
    public static ResearchSignal[] Extract(IEnumerable<ResearchDocument> documents, DateTimeOffset asOf, SignalVocabulary? options = null)
    {
        var settings = options ?? new();
        if (settings.MinimumDocuments < 1 || settings.MaximumFeatures is < 1 or > 128 || settings.MaximumTermsPerDocument < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        var docs = documents.Where(x => x.PublishedAt <= asOf && x.FirstSeenAt <= asOf && x.Kind != "gdelt-metadata").ToArray();
        Validate(docs);
        var terms = docs.Select(d => (Document: d, Tokens: Tokens(d.Text).Distinct(StringComparer.Ordinal).Take(settings.MaximumTermsPerDocument).ToArray())).ToArray();
        var vocabulary = terms.SelectMany(x => x.Tokens).GroupBy(x => x, StringComparer.Ordinal).Where(g => g.Count() >= settings.MinimumDocuments && g.Count() < docs.Length * 0.85).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(settings.MaximumFeatures).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        return Transform(docs, vocabulary.ToArray(), asOf);
    }

    // Vocabulary is fitted on training documents only; transformation accepts newly arriving documents.
    public static ResearchSignal[] Transform(IEnumerable<ResearchDocument> documents, string[] vocabulary, DateTimeOffset asOf)
    {
        var docs = documents.Where(d => d.PublishedAt <= asOf && d.FirstSeenAt <= asOf && d.Kind != "gdelt-metadata").OrderBy(d => d.FirstSeenAt).ThenBy(d => d.Id, StringComparer.Ordinal).ToArray();
        Validate(docs);
        var clusters = SemanticEvidenceClustering.Cluster(docs, asOf, new SemanticEvidenceOptions(MaximumDocuments: 100000));
        var clusterById = clusters.SelectMany(c => c.DocumentIds.Select(id => (id, c.Id))).ToDictionary(x => x.id, x => x.Id);
        return docs.SelectMany(d => Tokens(d.Text).Distinct(StringComparer.Ordinal).Where(t => vocabulary.Contains(t, StringComparer.Ordinal)).Select(t => new ResearchSignal(d.Id, t, 1, Max(d.PublishedAt, d.FirstSeenAt), d.Url, d.Verified, clusterById[d.Id], d.RelatedSymbols, "reported")).Concat((d.Claims ?? []).Select(c => new ResearchSignal(d.Id, "claim:" + c.Topic + ":" + c.Direction, 1, Max(d.PublishedAt, d.FirstSeenAt), d.Url, d.Verified, clusterById[d.Id], d.RelatedSymbols, c.Status)))).ToArray();
    }

    public static void Validate(IReadOnlyCollection<ResearchDocument> docs)
    {
        if (docs.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != docs.Count || docs.Any(x => string.IsNullOrWhiteSpace(x.Id) || string.IsNullOrWhiteSpace(x.Text) || x.Text.Length > 200_000 || x.FirstSeenAt < x.PublishedAt || !Uri.TryCreate(x.Url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Invalid, duplicate or temporally inconsistent research document");
        }

        foreach (var d in docs)
        {
            foreach (var claim in d.Claims ?? [])
            {
                if (string.IsNullOrWhiteSpace(claim.Evidence) || !d.Text.Contains(claim.Evidence, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(claim.Topic) || claim.Direction is not ("up" or "down" or "neutral" or "mixed") || claim.Status is not ("reported" or "rumor" or "denied" or "confirmed"))
                {
                    throw new ArgumentException("Invalid structured evidence claim");
                }
            }
        }
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a >= b ? a : b;
    private static IEnumerable<string> Tokens(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.ToLowerInvariant().Append(' '))
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
            }
            else if (sb.Length > 0)
            {
                var token = sb.ToString();
                sb.Clear();
                if (token.Length is >= 4 and <= 28 && !_stop.Contains(token) && !token.All(char.IsDigit))
                {
                    yield return token;
                }
            }
        }
    }
}
