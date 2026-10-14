using System.Text.Json;
using AlgoTrader.Persistence.Risk;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.Risk;

namespace AlgoTrader.Infrastructure;

public sealed class VerifiedRiskAgent(INativeSourceVersionReader sources, IInputSnapshotStore snapshots, IAgentContractStore results,
    RiskCalculationOptions options, IRiskFeatureStore features) : IRiskAgent
{
    public object Configuration => new
    {
        AlgorithmVersion = RiskCalculator.Version,
        ConfigurationHash = ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(options)),
        Options = options,
        SupportsPortfolio = false
    };

    public async Task<RiskResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        if (context.AlgorithmVersion != RiskCalculator.Version || context.RequestKey.Length > 295
            || context.ConfigurationHash != ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(options))
            || context.TemporalPolicyVersion != "native-source-v1"
            || context.Inputs.Any(input => input.Family != "market") || context.AsOfUtc > DateTimeOffset.UtcNow)
        {
            throw new ArgumentException("Risk request differs from its declared native input policy, algorithm or configuration.");
        }
        var snapshot = await snapshots.FreezeAsync(context, cancellationToken);
        var id = "Risk:" + snapshot.Id;
        var prior = await results.GetResultAsync(id, cancellationToken);
        if (prior is not null)
        {
            return ToResult(JsonSerializer.Deserialize<RiskAnalysis>(prior.PayloadJson) ?? throw new InvalidDataException("Risk result payload is absent."));
        }
        var bars = new List<NativeMarketObservation>();
        foreach (var input in snapshot.Context.Inputs)
        {
            bars.Add(await sources.GetMarketAsync(input.VersionId, cancellationToken));
        }
        if (snapshot.Context.Scope.Any(symbol => bars.All(bar => bar.Symbol != symbol)))
        {
            throw new ArgumentException("Every requested risk asset needs explicit frozen market inputs.");
        }
        var series = bars.GroupBy(bar => bar.Symbol, StringComparer.Ordinal).Select(group => new RiskSeries(group.Key, group.ToArray())).ToArray();
        var analysis = RiskCalculator.Calculate(series, snapshot.Context.AsOfUtc, options);
        var json = JsonSerializer.Serialize(analysis);
        await features.SaveAsync(id, snapshot.Id, json, cancellationToken);
        var status = analysis.Warnings.Length == 0 ? "complete" : "partial";
        await results.SaveResultAsync(new(id, "Risk", snapshot.Context, status, "Risk/2", json, DateTimeOffset.UtcNow, analysis.Warnings, []), cancellationToken);
        return ToResult(analysis);
    }

    private static RiskResult ToResult(RiskAnalysis analysis) => new(analysis.HasPortfolio, analysis.Metrics,
        analysis.Warnings.Concat(["portfolio-exposure-unavailable:no-frozen-positions"]).ToArray(), analysis);
}
