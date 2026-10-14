using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteAgentContractStore : IAgentContractStore
{
    public SqliteAgentContractStore(string connectionString) { }
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task SaveContextAsync(AnalysisContext context, CancellationToken cancellationToken) => throw new NotSupportedException("Contract persistence is not implemented.");
    public Task SaveResultAsync(AgentResultEnvelope result, CancellationToken cancellationToken) => throw new NotSupportedException("Contract persistence is not implemented.");
    public Task<AgentResultEnvelope?> GetResultAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException("Contract persistence is not implemented.");
}
