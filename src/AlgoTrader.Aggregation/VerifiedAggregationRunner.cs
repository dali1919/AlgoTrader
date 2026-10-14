using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;

namespace AlgoTrader.Aggregation;

public sealed class VerifiedAggregationRunner(IAgentContractStore results, IInputSnapshotStore snapshots,
    IAggregationStore store, AggregationOptions options, TimeProvider? clock = null)
{
    public object Configuration => new
    {
        AlgorithmVersion = ParameterScorer.Version,
        ConfigurationHash = ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(options)),
        Options = options,
        ScopePolicy = "explicit-union-of-specialist-scopes;no-inferred-asset-mapping"
    };

    public async Task<AgentResultEnvelope> RunAsync(AggregationRequest request, CancellationToken cancellationToken)
    {
        options.Validate();
        var context = AnalysisContractIntegrity.Canonicalize(request.Context);
        if (context.AlgorithmVersion != ParameterScorer.Version
            || context.ConfigurationHash != ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(options))
            || context.TemporalPolicyVersion != "native-source-v1" || context.AsOfUtc > (clock ?? TimeProvider.System).GetUtcNow()
            || context.Inputs.Length != 0 || request.ResultIds is not { Length: > 0 and <= 4 }
            || request.ResultIds.Any(string.IsNullOrWhiteSpace) || request.BaselineResultIds is { Length: > 8 })
        {
            throw new ArgumentException("Aggregation requires its declared scoring policy, no caller-supplied input proofs, and bounded explicit parent IDs.");
        }
        var currentIds = request.ResultIds.OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var baselineIds = (request.BaselineResultIds ?? []).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var allIds = currentIds.Concat(baselineIds).ToArray();
        if (allIds.Any(string.IsNullOrWhiteSpace) || allIds.Distinct(StringComparer.Ordinal).Count() != allIds.Length)
        {
            throw new ArgumentException("Aggregation parent IDs must be distinct.");
        }
        var parents = new List<AggregationParentSnapshot>();
        foreach (var id in allIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parent = await results.GetResultAsync(id, cancellationToken) ?? throw new KeyNotFoundException("Specialist result is absent: " + id);
            parent = AnalysisContractIntegrity.Canonicalize(parent);
            var snapshot = await snapshots.ReadAsync(parent.Context.RequestKey, cancellationToken)
                ?? throw new InvalidDataException("Specialist result has no verified frozen input snapshot: " + id);
            var json = JsonSerializer.Serialize(parent.Context);
            if (snapshot.Id != parent.Context.RequestKey || JsonSerializer.Serialize(snapshot.Context) != json
                || snapshot.ContentHash != ContentFingerprint.ComputeSha256Hex(json))
            {
                throw new InvalidDataException("Specialist frozen context does not match its result: " + id);
            }
            parents.Add(new(parent, snapshot));
        }
        var current = parents.Where(parent => currentIds.Contains(parent.Result.Id, StringComparer.Ordinal)).Select(parent => parent.Result).ToArray();
        var baselines = parents.Where(parent => baselineIds.Contains(parent.Result.Id, StringComparer.Ordinal)).Select(parent => parent.Result).ToArray();
        var analysis = new DeterministicAggregationService(options).Calculate(context, current, baselines);
        var frozenContext = AnalysisContractIntegrity.Canonicalize(context with
        {
            Inputs = parents.Select(parent => new AnalysisDataReference("agent-result", parent.Result.Id,
                ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(parent.Result)), parent.Result.Context.AsOfUtc)).ToArray()
        });
        var requestHash = ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(new
        {
            Context = frozenContext,
            CurrentResultIds = currentIds,
            BaselineResultIds = baselineIds,
            Options = options
        }));
        var existing = await store.ReadAsync(context.RequestKey, cancellationToken);
        if (existing is not null)
        {
            if (existing.RequestHash != requestHash)
            {
                throw new InvalidOperationException("Aggregation request keys are immutable; use a new key.");
            }
            return existing.Result;
        }
        var reasons = analysis.Conflicts.Concat(analysis.MissingAgents.Select(agent => "missing-agent:" + agent))
            .Concat(current.Where(parent => parent.Status != "complete").Select(parent => "parent-status:" + parent.Agent + ":" + parent.Status))
            .Concat(analysis.Coverage < 1 ? ["incomplete-parameter-coverage"] : Array.Empty<string>()).ToArray();
        var result = AnalysisContractIntegrity.Canonicalize(new AgentResultEnvelope("Aggregation:" + requestHash, "Aggregation", frozenContext,
            reasons.Length == 0 ? "complete" : "partial", "Aggregation/2", JsonSerializer.Serialize(analysis),
            (clock ?? TimeProvider.System).GetUtcNow(), reasons, allIds));
        await store.SaveAsync(new(requestHash, result, parents.ToArray()), cancellationToken);
        return (await store.ReadAsync(context.RequestKey, cancellationToken)
            ?? throw new InvalidDataException("Persisted aggregation is missing.")).Result;
    }
}
