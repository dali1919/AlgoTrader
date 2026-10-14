using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.Macro;
using AlgoTrader.Equity;

namespace AlgoTrader.Infrastructure;

public sealed class MacroEquityAnalysisRunner(IInputSnapshotStore snapshots, IAgentContractStore results,
    IMacroAgent macro, IEquityAgent equity, MacroEquityExecutionOptions options, AlgoTrader.Persistence.ISpecialistPersistenceProvider? persistence = null)
{
    public async Task<AgentResultEnvelope> RunAsync(string agent, AnalysisContext context, CancellationToken cancellationToken)
    {
        if (agent is not ("Macro" or "Equity"))
        {
            throw new ArgumentException("This execution service supports Macro and Equity only.");
        }
        if (agent == "Macro" ? !options.MacroEnabled : !options.EquityEnabled)
        {
            throw new InvalidOperationException(agent + " manual execution is disabled; explicitly enable its module first.");
        }
        context = AnalysisContractIntegrity.Canonicalize(context);
        var version = agent == "Macro" ? MacroEquityAnalysisProfile.MacroVersion : MacroEquityAnalysisProfile.EquityVersion;
        var configuration = agent == "Macro" ? MacroEquityAnalysisProfile.MacroConfigurationHash : MacroEquityAnalysisProfile.EquityConfigurationHash;
        if (context.AlgorithmVersion != version || context.ConfigurationHash != configuration
            || context.TemporalPolicyVersion != "native-source-v1")
        {
            throw new InvalidOperationException("The requested algorithm/configuration must match the explicit deterministic native-source profile.");
        }
        if (context.AsOfUtc > DateTimeOffset.UtcNow)
        {
            throw new ArgumentException("Analysis cutoff cannot be in the future.");
        }
        var domain = agent == "Macro" ? AlgoTrader.Persistence.PersistenceDomain.Macro : AlgoTrader.Persistence.PersistenceDomain.Equity;
        var snapshotStore = persistence?.Resolve<IInputSnapshotStore>(domain) ?? snapshots;
        var resultStore = persistence?.Resolve<IAgentContractStore>(domain) ?? results;
        var snapshot = await snapshotStore.FreezeAsync(context, cancellationToken);
        context = snapshot.Context;
        var id = agent.ToLowerInvariant() + "-" + ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(context));
        var existing = await resultStore.GetResultAsync(id, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }
        AnalysisMetric[] metrics;
        string[] warnings;
        string json;
        if (agent == "Macro")
        {
            var payload = await macro.RunAsync(context, cancellationToken);
            metrics = payload.Metrics;
            warnings = payload.Warnings;
            json = JsonSerializer.Serialize(payload);
        }
        else
        {
            var payload = await equity.RunAsync(context, cancellationToken);
            metrics = payload.Metrics;
            warnings = payload.Warnings;
            json = JsonSerializer.Serialize(payload);
        }
        var status = metrics.All(x => x.Value is null) ? "unavailable" : warnings.Length > 0 ? "partial" : "complete";
        var result = new AgentResultEnvelope(id, agent, context, status, agent + "/2", json,
            DateTimeOffset.UtcNow, warnings, []);
        await resultStore.SaveResultAsync(result, cancellationToken);
        return await resultStore.GetResultAsync(id, cancellationToken)
            ?? throw new InvalidDataException("Persisted analysis result is missing.");
    }
}
