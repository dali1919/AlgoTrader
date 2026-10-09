using AlgoTrader.Domain;

namespace AlgoTrader.Application;

// Shares the exact same cache, quotas, evidence sink and retry behavior as scheduled research.
public sealed class AutonomousResearchAgent(ResearchPipeline pipeline)
{
    public async Task<AgentRunReport> RunAsync(string topic, ResearchAgentPolicy policy, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(topic) || topic.Length > 300 || policy.MaxSearches is < 1 or > 10 || policy.MaxResultsPerSearch is < 1 or > 10 || policy.MaxDocuments is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(policy));
        }

        var queries = new[]
        {
            topic,
            $"site:federalreserve.gov {topic}",
            $"site:ecb.europa.eu {topic}"}.Take(policy.MaxSearches).ToArray();
        int remaining = policy.MaxDocuments, searches = 0, documents = 0, extracted = 0, skipped = 0;
        foreach (var query in queries)
        {
            if (remaining == 0)
            {
                break;
            }

            int count = Math.Min(remaining, policy.MaxResultsPerSearch);
            var report = await pipeline.RunAsync(new(topic, query, count), cancellationToken);
            remaining -= count;
            searches += report.Searches;
            documents += report.Documents;
            extracted += report.Extracted;
            skipped += report.Skipped;
        }

        // Outcomes come from the same pipeline used by scheduled missions.
        return new(searches, documents, extracted, skipped, queries.Take(searches).ToArray());
    }
}
