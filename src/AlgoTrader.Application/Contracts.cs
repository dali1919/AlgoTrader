using AlgoTrader.Domain;
namespace AlgoTrader.Application;
public interface IWebSearch { Task<IReadOnlyList<WebHit>> SearchAsync(string query,int count,CancellationToken ct); }
public interface IWebDocumentFetcher { Task<string?> FetchTextAsync(string url,CancellationToken ct); }
public interface IAiExtractor { Task<(string Json,decimal ActualCostUsd)> ExtractAsync(SourceDocument doc,CancellationToken ct); }
public interface IRepository {
 Task InitializeAsync(CancellationToken ct);
 Task<bool> SaveDocumentAsync(SourceDocument doc,CancellationToken ct);
 Task SaveSignalAsync(SignalRecord signal,CancellationToken ct);
 Task<IReadOnlyList<SignalRecord>> LatestSignalsAsync(int take,CancellationToken ct);
 Task<IReadOnlyList<SourceDocument>> LatestDocumentsAsync(int take,CancellationToken ct);
}
public interface IBudgetGuard {
 Task<string?> ReserveAsync(string category,decimal maximumUsd,CancellationToken ct);
 Task SettleAsync(string reservationId,decimal actualUsd,CancellationToken ct);
 Task<BudgetStatus> GetStatusAsync(CancellationToken ct);
}
