using System.Security.Cryptography;
using System.Text;
using AlgoTrader.Domain;
using Microsoft.Extensions.Logging;
namespace AlgoTrader.Application;
public sealed record PipelineRunReport(int Searches,int Documents,int Extracted,int Skipped);
public sealed class ResearchPipeline(IWebSearch search,IWebDocumentFetcher fetch,DocumentAnalysisService analysis,IRepository db,
    IBudgetGuard budget,DocumentPreFilter filter,IAnalyzedDocumentSink sink,ILogger<ResearchPipeline> log)
{
    public async Task<PipelineRunReport> RunAsync(ResearchMission mission,CancellationToken ct)
    {
        int documents=0,extracted=0,skipped=0;
        var cap=search.MaximumCostUsd;
        var reservation=cap>0?await budget.ReserveAsync("search",cap,ct):null;
        if(cap>0&&reservation is null)return new(0,0,0,0);
        IReadOnlyList<WebHit> hits;
        try {hits=await search.SearchAsync(mission.Query,Math.Clamp(mission.MaxResults,1,10),ct);if(reservation is not null)await budget.SettleAsync(reservation,cap,ct);}
        catch(Exception ex) when(ex is not OperationCanceledException){log.LogError(ex,"Search failed; reservation retained if applicable");return new(1,0,0,0);}
        foreach(var hit in hits)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                documents++;
                var content=await fetch.FetchTextAsync(hit.Url,ct);if(string.IsNullOrWhiteSpace(content))continue;
                var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
                var id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hit.Url+"|"+hash)));
                var doc=new SourceDocument(id,mission.Name,hit.Title,hit.Url,content,DateTimeOffset.UtcNow,hash);
                await db.SaveDocumentAsync(doc,ct);
                doc=await db.FindDocumentAsync(id,ct)??doc;
                if(await db.HasSignalAsync(id,analysis.Version,ct)){skipped++;continue;}
                var decision=filter.Evaluate(doc);if(!decision.Accepted){skipped++;log.LogInformation("Filtered {Id}: {Reason}",id,decision.Reason);continue;}
                var json=await analysis.AnalyzeAsync(decision.Prepared!,ct);if(json is null)break;
                await sink.SaveAsync(decision.Prepared!,analysis.Version,json,ct);
                await db.SaveSignalAsync(new(Guid.NewGuid().ToString("N"),doc.Id,analysis.Version,json,DateTimeOffset.UtcNow),ct);
                extracted++;
                log.LogInformation("Processed {Url}; filter={Reason}",hit.Url,decision.Reason);
            }
            catch(Exception ex) when(ex is not OperationCanceledException){log.LogWarning(ex,"Document processing failed {Url}; retry remains possible",hit.Url);}
        }
        return new(1,documents,extracted,skipped);
    }
}
