using AlgoTrader.Domain;
using Microsoft.Extensions.Logging;
namespace AlgoTrader.Application;
// Bounded agent: iterative discovery, no autonomous order placement, no arbitrary URL fetching.
public sealed record ResearchAgentPolicy(int MaxSearches=3,int MaxResultsPerSearch=5,int MaxDocuments=10);
public sealed record AgentRunReport(int Searches,int Documents,int Extracted,int Skipped,string[] Queries);
public sealed class AutonomousResearchAgent(IWebSearch search,IWebDocumentFetcher fetch,IAiExtractor ai,IRepository store,IBudgetGuard budget,DocumentPreFilter filter,MonthlyDocumentQuota quota,ILogger<AutonomousResearchAgent> log){
 public async Task<AgentRunReport> RunAsync(string topic,ResearchAgentPolicy policy,CancellationToken ct){
  if(policy.MaxSearches is <1 or >10||policy.MaxResultsPerSearch is <1 or >10||policy.MaxDocuments is <1 or >50)throw new ArgumentOutOfRangeException(nameof(policy));
  // Query expansion is bounded and deterministic. The LLM analyzes retrieved content only.
  var queries=new[]{topic,$"site:federalreserve.gov {topic}",$"site:ecb.europa.eu {topic}"}.Take(policy.MaxSearches).ToArray();
  int searches=0,documents=0,extracted=0,skipped=0;var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var query in queries){
   ct.ThrowIfCancellationRequested();
   const decimal searchCap=0.01m;
   var ticket=await budget.ReserveAsync("search",searchCap,ct);if(ticket==null)break;
   IReadOnlyList<WebHit> hits;
   try{hits=await search.SearchAsync(query,policy.MaxResultsPerSearch,ct);await budget.SettleAsync(ticket,searchCap,ct);searches++;}
   catch(Exception ex)when(ex is not OperationCanceledException){log.LogWarning(ex,"Search failed; reservation remains pending");continue;}
   foreach(var hit in hits){
    if(documents>=policy.MaxDocuments)break;
    if(!visited.Add(hit.Url)){skipped++;continue;}
    try{
     var content=await fetch.FetchTextAsync(hit.Url,ct);
     if(string.IsNullOrWhiteSpace(content)||content.Length<150){skipped++;continue;}
     var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content)));
     var id=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(hit.Url)));
     var doc=new SourceDocument(id,topic,hit.Title,hit.Url,content,DateTimeOffset.UtcNow,hash);
     if(!await store.SaveDocumentAsync(doc,ct)){skipped++;continue;}documents++;
     var decision=filter.Evaluate(doc);if(!decision.Accepted){skipped++;continue;}
     const decimal aiCap=0.03m;
     var reservation=await budget.ReserveAsync("ai",aiCap,ct);if(reservation==null)return new(searches,documents,extracted,skipped,queries);
     if(!await quota.TryReserveAsync(ct)){await budget.SettleAsync(reservation,0m,ct);return new(searches,documents,extracted,skipped,queries);}
     try{var (json,cost)=await ai.ExtractAsync(decision.Prepared!,ct);if(cost>aiCap)throw new InvalidOperationException("Actual cost exceeded reserved bound; inspect provider usage");await store.SaveSignalAsync(new SignalRecord(Guid.NewGuid().ToString("N"),doc.Id,"configured-model",json,DateTimeOffset.UtcNow),ct);await budget.SettleAsync(reservation,cost,ct);extracted++;}
     catch(Exception ex)when(ex is not OperationCanceledException){log.LogWarning(ex,"Extraction failed; budget reservation retained");}
    }catch(Exception ex)when(ex is not OperationCanceledException){log.LogWarning(ex,"Document rejected {Url}",hit.Url);skipped++;}
   }
   if(documents>=policy.MaxDocuments)break;
  }
  return new(searches,documents,extracted,skipped,queries);
 }
}
