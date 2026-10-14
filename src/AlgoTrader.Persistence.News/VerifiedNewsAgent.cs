using System.Text.Json;
using AlgoTrader.Persistence.News;
using AlgoTrader.Application;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.News;

namespace AlgoTrader.Infrastructure;

public sealed class VerifiedNewsAgent(INativeSourceVersionReader sources, IInputSnapshotStore snapshots, IAgentContractStore results,
    INewsEvidenceModel model, IMonthlyDocumentQuota quota, INewsModelCache cache, NewsAgentOptions options) : INewsAgent
{
    public object Configuration => new
    {
        AlgorithmVersion = NewsAgentConfiguration.AlgorithmVersion,
        ConfigurationHash = NewsAgentConfiguration.Hash(options, model.Version),
        ModelVersion = model.Version,
        Options = options,
        PassageOffsetConvention = "UTF-16-code-units",
        Capability = model.Version.StartsWith("offline-lexicon-", StringComparison.Ordinal) ? "lexical-sentiment-only;no-event-or-entity-inference" : "substitutable-evidence-findings"
    };

    public async Task<NewsResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        if (context.AlgorithmVersion != NewsAgentConfiguration.AlgorithmVersion || context.RequestKey.Length > 295
            || context.ConfigurationHash != NewsAgentConfiguration.Hash(options, model.Version)
            || context.TemporalPolicyVersion != "native-source-v1"
            || context.Inputs.Any(input => input.Family is not ("document" or "news-event")) || context.AsOfUtc > DateTimeOffset.UtcNow
            || string.IsNullOrWhiteSpace(options.PromptVersion) || options.PromptVersion.Length > 100 || options.PromptVersion.Any(char.IsControl)
            || options.MaximumDocuments is < 1 or > 32 || options.MaximumPassages is < 1 or > 64 || options.PassageCharacters is < 2 or > 8000)
        {
            throw new ArgumentException("News request differs from its declared input policy, model or configuration.");
        }
        var snapshot = await snapshots.FreezeAsync(context, cancellationToken);
        var resultId = "News:" + snapshot.Id;
        var prior = await results.GetResultAsync(resultId, cancellationToken);
        if (prior is not null)
        {
            return ToResult(JsonSerializer.Deserialize<NewsAnalysis>(prior.PayloadJson) ?? throw new InvalidDataException("News result payload is absent."));
        }
        var documents = new List<AnalysisDocumentSource>();
        var eventIds = new List<string>();
        foreach (var input in snapshot.Context.Inputs)
        {
            if (input.Family == "document")
            {
                documents.Add(await sources.GetDocumentAsync(input.VersionId, cancellationToken));
            }
            else
            {
                eventIds.Add((await sources.GetNewsEventAsync(input.VersionId, cancellationToken)).GlobalEventId);
            }
        }
        if (documents.Count > options.MaximumDocuments)
        {
            throw new ArgumentException("Too many frozen documents for the configured news profile; split the request explicitly.");
        }
        var findings = new List<NewsFinding>();
        var passages = new List<NewsPassage>();
        var warnings = new List<string>();
        foreach (var document in documents.GroupBy(value => value.ContentHash, StringComparer.Ordinal).Select(group => group.First()))
        {
            var selected = NewsPassageSelector.Select(document.VersionId, document.ContentHash, document.Text, options.MaximumPassages, options.PassageCharacters);
            passages.AddRange(selected);
            if (document.Text.Length > options.MaximumPassages * options.PassageCharacters)
            {
                warnings.Add("selected-passages-only:" + document.VersionId);
            }
            var neutral = selected.Select(passage => passage with { DocumentVersionId = "content:" + document.ContentHash }).ToArray();
            var key = ContentFingerprint.ComputeSha256Hex(context.ConfigurationHash + "|" + document.ContentHash);
            var json = await cache.ReadAsync(key, cancellationToken);
            if (json is null)
            {
                if (!await cache.TryClaimAsync(key, cancellationToken))
                {
                    warnings.Add("model-call-claimed-or-failed:" + document.VersionId);
                    continue;
                }
                if (model.RequiresQuota && !await quota.TryReserveAsync(cancellationToken))
                {
                    await cache.FailAsync(key, "monthly-quota-exhausted", cancellationToken);
                    warnings.Add("monthly-quota-exhausted:" + document.VersionId);
                    continue;
                }
                try
                {
                    json = await model.ExtractAsync(neutral, cancellationToken);
                    _ = NewsResponseValidator.Parse(json, neutral);
                    await cache.CompleteAsync(key, json, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    await cache.FailAsync(key, "model-call-cancelled", CancellationToken.None);
                    throw;
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidDataException or HttpRequestException or InvalidOperationException)
                {
                    await cache.FailAsync(key, "model-failed:" + exception.GetType().Name, cancellationToken);
                    warnings.Add("model-failed:" + document.VersionId);
                    continue;
                }
            }
            findings.AddRange(NewsResponseValidator.Parse(json, neutral).Select(finding => finding with { DocumentVersionId = document.VersionId }));
        }
        if (documents.Count == 0)
        {
            warnings.Add("article-text-unavailable:news-event-metadata-is-not-article-content");
        }
        if (model.Version.StartsWith("offline-lexicon-", StringComparison.Ordinal))
        {
            // A transparent lexical feature is not a calibrated probability or a fact-check.
            warnings.Add("sentiment-method:uncalibrated-offline-lexicon");
        }
        var analysis = new NewsAnalysis(eventIds.Distinct(StringComparer.Ordinal).ToArray(), documents.Select(value => value.VersionId).ToArray(),
            findings.ToArray(), passages.ToArray(), model.Version, warnings.ToArray())
        {
            Options = options,
            SelectorVersion = NewsPassageSelector.Version,
            SourceGroups = documents.GroupBy(value => value.ContentHash, StringComparer.Ordinal).Select(group => new NewsSourceGroup(group.Key,
                group.Select(value => value.VersionId).OrderBy(value => value, StringComparer.Ordinal).ToArray(),
                group.Select(value => value.SourceUrl).Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal).ToArray())).ToArray()
        };
        var failures = warnings.Where(value => !value.StartsWith("sentiment-method:", StringComparison.Ordinal)).ToArray();
        var status = documents.Count == 0 ? "unavailable" : failures.Length == 0 ? "complete" : "partial";
        await results.SaveResultAsync(new(resultId, "News", snapshot.Context, status, "News/2", JsonSerializer.Serialize(analysis),
            DateTimeOffset.UtcNow, failures, []), cancellationToken);
        return ToResult(analysis);
    }

    private static NewsResult ToResult(NewsAnalysis analysis) => new(analysis.EventIds, analysis.DocumentVersionIds,
        analysis.Findings.Select(finding => new AnalysisMetric("sentiment:" + finding.DocumentVersionId, finding.Sentiment, "lexical-or-model-score[-1,1]", analysis.ModelVersion)).ToArray(), analysis.Warnings, analysis);
}
