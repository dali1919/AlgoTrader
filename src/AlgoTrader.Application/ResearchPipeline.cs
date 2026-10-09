using System.Security.Cryptography;
using System.Text;
using AlgoTrader.Domain;
using Microsoft.Extensions.Logging;
namespace AlgoTrader.Application;
public sealed class ResearchPipeline(IWebSearch search,IWebDocumentFetcher fetch,IAiExtractor ai,IRepository db,IBudgetGuard budget,DocumentPreFilter filter,MonthlyDocumentQuota quota,ILogger<ResearchPipeline> log) {
 public async Task RunAsync(ResearchMission mission,CancellationToken ct) {
  // Reserve an upper bound before invoking a billable search API.
  const decimal searchCeiling=0.01m;
  var searchReservation=await budget.ReserveAsync("search",searchCeiling,ct);
  if(searchReservation is null){log.LogWarning("Search blocked by budget guard");return;}
  IReadOnlyList<WebHit> hits;
  try { hits=await search.SearchAsync(mission.Query,Math.Clamp(mission.MaxResults,1,10),ct);await budget.SettleAsync(searchReservation,searchCeiling,ct); }
  catch(Exception ex){log.LogError(ex,"Search failed; reservation retained pending reconciliation");return;}
  foreach(var hit in hits) {
   ct.ThrowIfCancellationRequested();
   try {
    var content=await fetch.FetchTextAsync(hit.Url,ct);
    if(string.IsNullOrWhiteSpace(content) || content.Length<150)continue;
    var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    var id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hit.Url)));
    var doc=new SourceDocument(id,mission.Name,hit.Title,hit.Url,content,DateTimeOffset.UtcNow,hash);
    if(!await db.SaveDocumentAsync(doc,ct))continue;
    var decision=filter.Evaluate(doc);if(!decision.Accepted){log.LogDebug("Document filtered: {Reason}",decision.Reason);continue;}
    // Conservative reservation: max 12k input chars (~6k tokens), max 400 output tokens.
    const decimal extractionCeiling=0.03m;
    var reservation=await budget.ReserveAsync("ai",extractionCeiling,ct);
    if(reservation is null){log.LogWarning("AI extraction blocked by budget");break;}
    if(!await quota.TryReserveAsync(ct)){await budget.SettleAsync(reservation,0m,ct);log.LogWarning("Monthly document analysis quota reached");break;}
    try {
     var (json,cost)=await ai.ExtractAsync(decision.Prepared!,ct);
     await db.SaveSignalAsync(new SignalRecord(Guid.NewGuid().ToString("N"),doc.Id,"configured-model",json,DateTimeOffset.UtcNow),ct);
     await budget.SettleAsync(reservation,cost,ct);
     log.LogInformation("Processed {Url}",hit.Url);
    } catch(Exception ex){log.LogError(ex,"Extraction failed for {Url}; reservation retained",hit.Url);}
   }catch(Exception ex) when(ex is not OperationCanceledException){log.LogWarning(ex,"Skipping {Url}",hit.Url);}
  }
 }
}
