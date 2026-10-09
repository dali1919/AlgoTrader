using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AlgoTrader.Prediction;

public static class SemanticEvidenceClustering
{
    // Character n-gram embeddings are a local, deterministic semantic APPROXIMATION,
    // not an LLM or multilingual sentence transformer. Only corroboration, not truth, is assessed.
    public static double[] Embed(string text, int dimensions = 256)
    {
        if (dimensions is < 64 or > 2048)
        {
            throw new ArgumentOutOfRangeException(nameof(dimensions));
        }

        var result = new double[dimensions];
        var normalized = Regex.Replace(text.ToLowerInvariant(), @"\s+", " ").Trim();
        foreach (var word in Regex.Matches(normalized, @"[\p{L}\p{N}]{3,}").Select(x => x.Value).Distinct().Take(500))
        {
            var padded = "^" + word + "$";
            for (int i = 0; i <= padded.Length - 3; i++)
            {
                var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(padded.Substring(i, 3)));
                int index = (int)(BitConverter.ToUInt32(bytes, 0) % (uint)dimensions);
                result[index] += (bytes[4] & 1) == 0 ? 1 : -1;
            }
        }

        var norm = Math.Sqrt(result.Sum(x => x * x));
        if (norm > 0)
        {
            for (int i = 0; i < result.Length; i++)
            {
                result[i] /= norm;
            }
        }

        return result;
    }

    public static EvidenceCluster[] Cluster(IEnumerable<ResearchDocument> documents, DateTimeOffset asOf, SemanticEvidenceOptions? options = null)
    {
        var settings = options ?? new();
        if (!double.IsFinite(settings.SimilarityThreshold) || settings.Dimensions is < 64 or > 2048 || settings.MaximumDocuments is < 1 or > 100000 || settings.SimilarityThreshold is < 0.2 or > 1 || settings.MinimumIndependentPublishers is < 2 or > 10)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        var docs = documents.Where(d => d.PublishedAt <= asOf && d.FirstSeenAt <= asOf).OrderBy(d => d.FirstSeenAt).ThenBy(d => d.Id, StringComparer.Ordinal).Take(settings.MaximumDocuments).ToArray();
        ResearchSignalExtractor.Validate(docs);
        var groups = new List<List<ResearchDocument>>();
        var centroids = new List<double[]>();
        foreach (var doc in docs)
        {
            var vector = Embed(doc.Text, settings.Dimensions);
            int best = -1;
            double similarity = settings.SimilarityThreshold;
            for (int i = 0; i < centroids.Count; i++)
            {
                var norm = Math.Sqrt(centroids[i].Sum(x => x * x));
                var score = norm == 0 ? 0 : vector.Zip(centroids[i], (a, b) => a * b).Sum() / norm;
                if (score > similarity)
                {
                    best = i;
                    similarity = score;
                }
            }

            if (best < 0)
            {
                groups.Add(new() { doc });
                centroids.Add(vector);
            }
            else
            {
                groups[best].Add(doc);
                var centroid = centroids[best];
                for (int j = 0; j < centroid.Length; j++)
                {
                    centroid[j] += vector[j];
                }
                // Keep vector sums; normalize only for comparisons to avoid recency-biased centroids.
            }
        }

        return groups.Select(g =>
        {
            var publishers = g.Select(d => d.Publisher.ToLowerInvariant().Trim()).Where(x => x.Length > 0).Distinct().ToArray();
            return new EvidenceCluster("cluster:" + g[0].Id, g.Select(d => d.Id).ToArray(), publishers, g[0].Text[..Math.Min(g[0].Text.Length, 500)], g.Min(d => d.FirstSeenAt), publishers.Length, publishers.Length >= settings.MinimumIndependentPublishers, g.Any(d => !d.Verified));
        }).ToArray();
    }
}
