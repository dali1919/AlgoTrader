using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using AlgoTrader.Domain;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Application;

public sealed class ResearchPipeline(IWebSearch search, IWebDocumentFetcher documentFetcher, DocumentAnalysisService documentAnalysis, IRepository repository, IBudgetGuard budgetGuard, DocumentPreFilter documentFilter, IAnalyzedDocumentSink documentSink, ILogger<ResearchPipeline> logger)
{
    public async Task<PipelineRunReport> RunAsync(ResearchMission mission, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        using var activity = ResearchPipelineTelemetry.ActivitySource.StartActivity("research.pipeline.run");
        int documents = 0;
        int extracted = 0;
        int skipped = 0;
        var maximumSearchCost = search.MaximumCostUsd;
        var reservation = maximumSearchCost > 0 ? await budgetGuard.ReserveAsync("search", maximumSearchCost, cancellationToken) : null;
        if (maximumSearchCost > 0 && reservation is null)
        {
            var denied = new PipelineRunReport(0, 0, 0, 0);
            ResearchPipelineTelemetry.RecordCompleted("budget_denied", denied, stopwatch.Elapsed);
            activity?.SetTag("research.outcome", "budget_denied");
            return denied;
        }

        IReadOnlyList<WebHit> hits;
        try
        {
            hits = await search.SearchAsync(mission.Query, Math.Clamp(mission.MaxResults, 1, 10), cancellationToken);
            if (reservation is not null)
            {
                await budgetGuard.SettleAsync(reservation, maximumSearchCost, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Search failed; reservation retained if applicable");
            var failed = new PipelineRunReport(1, 0, 0, 0);
            ResearchPipelineTelemetry.RecordCompleted("search_failed", failed, stopwatch.Elapsed);
            activity?.SetTag("research.outcome", "search_failed");
            return failed;
        }

        foreach (var hit in hits)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                documents++;
                var content = await documentFetcher.FetchTextAsync(hit.Url, cancellationToken);
                if (string.IsNullOrWhiteSpace(content))
                {
                    continue;
                }

                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
                var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hit.Url + "|" + hash)));
                var document = new SourceDocument(id, mission.Name, hit.Title, hit.Url, content, DateTimeOffset.UtcNow, hash);
                await repository.SaveDocumentAsync(document, cancellationToken);
                document = await repository.FindDocumentAsync(id, cancellationToken) ?? document;
                if (await repository.HasSignalAsync(id, documentAnalysis.Version, cancellationToken))
                {
                    skipped++;
                    continue;
                }

                var decision = documentFilter.Evaluate(document);
                if (!decision.Accepted)
                {
                    skipped++;
                    logger.LogInformation("Filtered {Id}: {Reason}", id, decision.Reason);
                    continue;
                }

                var preparedDocument = decision.Prepared ?? throw new InvalidOperationException("An accepted filter decision must contain a prepared document.");
                var json = await documentAnalysis.AnalyzeAsync(preparedDocument, cancellationToken);
                if (json is null)
                {
                    break;
                }

                await documentSink.SaveAsync(preparedDocument, documentAnalysis.Version, json, cancellationToken);
                await repository.SaveSignalAsync(new(Guid.NewGuid().ToString("N"), document.Id, documentAnalysis.Version, json, DateTimeOffset.UtcNow), cancellationToken);
                extracted++;
                logger.LogInformation("Processed {Url}; filter={Reason}", hit.Url, decision.Reason);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Document processing failed {Url}; retry remains possible", hit.Url);
            }
        }

        var report = new PipelineRunReport(1, documents, extracted, skipped);
        ResearchPipelineTelemetry.RecordCompleted("completed", report, stopwatch.Elapsed);
        activity?.SetTag("research.outcome", "completed");
        activity?.SetTag("research.documents", documents);
        activity?.SetTag("research.extracted", extracted);
        return report;
    }
}
