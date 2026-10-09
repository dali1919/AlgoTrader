using System.Security.Cryptography;
using System.Text;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;
namespace AlgoTrader.Application;

public interface IAnalyzedDocumentSink { Task SaveAsync(SourceDocument document,string modelVersion,string json,CancellationToken ct); }
public sealed class DocumentAnalysisService(IAiExtractor ai,IBudgetGuard budget,MonthlyDocumentQuota quota,string connection)
{
    private readonly SemaphoreSlim gate=new(1,1);
    public string Version=>ai.Version;
    public async Task<string?> AnalyzeAsync(SourceDocument document,CancellationToken ct)
    {
        // One singleton coordinator serves both research entry points. SQLite quota reservations remain cross-process atomic.
        await gate.WaitAsync(ct);
        try
        {
            await using var db=new SqliteConnection(connection);await db.OpenAsync(ct);
            await using var cmd=db.CreateCommand();cmd.CommandText="CREATE TABLE IF NOT EXISTS extraction_cache(cache_key TEXT PRIMARY KEY,json TEXT NOT NULL,model_version TEXT NOT NULL,created_at TEXT NOT NULL)";await cmd.ExecuteNonQueryAsync(ct);
            var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ai.Version+"\n"+document.Text)));
            cmd.CommandText="SELECT json FROM extraction_cache WHERE cache_key=$key";cmd.Parameters.AddWithValue("$key",key);
            if(await cmd.ExecuteScalarAsync(ct) is string cached)return cached;
            var reservation=await budget.ReserveAsync("ai",ai.MaximumCostUsd(document),ct);if(reservation is null)return null;
            if(!await quota.TryReserveAsync(ct)){await budget.SettleAsync(reservation,0,ct);return null;}
            // Unknown-cost failures retain the reservation. No automatic retry of billable requests.
            var (json,cost)=await ai.ExtractAsync(document,ct);
            await budget.SettleAsync(reservation,cost,ct);
            cmd.CommandText="INSERT OR IGNORE INTO extraction_cache VALUES($key,$json,$version,$at)";
            cmd.Parameters.AddWithValue("$json",json);cmd.Parameters.AddWithValue("$version",ai.Version);cmd.Parameters.AddWithValue("$at",DateTimeOffset.UtcNow.ToString("O"));await cmd.ExecuteNonQueryAsync(ct);
            return json;
        }
        finally {gate.Release();}
    }
}
