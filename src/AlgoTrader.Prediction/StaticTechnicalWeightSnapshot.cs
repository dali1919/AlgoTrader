using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

public sealed class StaticTechnicalWeightSnapshot
{
    public string Id
    {
        get;
    }
    public string SourceVersion
    {
        get;
    }
    public DateTimeOffset AvailableAt
    {
        get;
    }
    public StaticTechnicalParameters Parameters
    {
        get;
    }
    public IReadOnlyDictionary<string, double> FactorWeights
    {
        get;
    }
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> VariableWeights
    {
        get;
    }

    public StaticTechnicalWeightSnapshot(string sourceVersion, DateTimeOffset availableAt,
        StaticTechnicalConfiguration configuration, string regime)
    {
        Validate(configuration);
        if (string.IsNullOrWhiteSpace(sourceVersion) || !configuration.FactorWeights.TryGetValue(regime, out var weights))
        {
            throw new ArgumentException("A version and a supported regime are required.");
        }
        SourceVersion = sourceVersion;
        AvailableAt = availableAt;
        Parameters = configuration.Parameters with
        {
        };
        FactorWeights = Freeze(weights);
        VariableWeights = new ReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>(
            configuration.VariableWeights.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .ToDictionary(pair => pair.Key, pair => Freeze(pair.Value), StringComparer.Ordinal));
        Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            SourceVersion,
            AvailableAt,
            Regime = regime,
            Parameters,
            FactorWeights,
            VariableWeights
        }))));
    }

    internal static void Validate(StaticTechnicalConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration.Version) || configuration.FactorWeights is null
            || configuration.VariableWeights is null || configuration.Parameters is null)
        {
            throw new ArgumentException("Configuration, version and parameters are required.");
        }
        string[] regimes = ["Bull", "Bear", "Sideways", "Transition"];
        string[] factors = ["Trend", "Momentum", "Volume", "Structure"];
        if (!configuration.FactorWeights.Keys.Order().SequenceEqual(regimes.Order()))
        {
            throw new ArgumentException("Every regime requires an explicit weight set.");
        }
        foreach (var weights in configuration.FactorWeights.Values)
        {
            ValidateWeights(weights, factors);
        }
        var expected = new Dictionary<string, string[]>
        {
            ["Trend"] = ["Sma50Distance", "Sma500Distance", "Sma50Slope", "Sma500Slope"],
            ["Momentum"] = ["Rsi14", "MacdHistogram", "Roc20", "Roc60"],
            ["Volume"] = ["Obv20", "VolumeTrend"],
            ["Structure"] = ["HigherHigh", "HigherLow"],
            ["Volatility"] = ["Atr14", "HistoricalVolatility20", "BollingerWidth20"]
        };
        if (!configuration.VariableWeights.Keys.Order().SequenceEqual(expected.Keys.Order()))
        {
            throw new ArgumentException("Variable groups must match the declared factor schema.");
        }
        foreach (var (factor, names) in expected)
        {
            ValidateWeights(configuration.VariableWeights[factor], names);
        }
        var p = configuration.Parameters;
        double[] positive = [p.Sma50DistanceScale, p.Sma500DistanceScale, p.Sma50SlopeScale, p.Sma500SlopeScale,
            p.RsiScale, p.MacdAtrScale, p.RocVolatilityScale, p.VolumeTrendScale, p.PivotAtrScale, p.RegimeAtrScale,
            p.CrashReturnThreshold, p.CrashVolatilityMultiplier, p.CrashDrawdownThreshold, p.MaximumDataAgeDays, p.SessionsPerYear];
        double[] unit = [p.RegimeDirectionalThreshold, p.RegimeSidewaysThreshold, p.RiskHighThreshold,
            p.RiskPenaltyMaximum, p.MinimumCoverage];
        if (positive.Any(x => !double.IsFinite(x) || x <= 0) || unit.Any(x => !double.IsFinite(x) || x < 0 || x > 1)
            || p.RegimeSidewaysThreshold >= p.RegimeDirectionalThreshold || p.RiskHighThreshold <= 0 || p.RiskHighThreshold >= 1
            || !double.IsFinite(p.MinimumConfidence) || p.MinimumConfidence < 0 || p.MinimumConfidence > 100
            || p.PivotRadius < 1 || p.PivotMaximumAgeSessions < 1 || p.RegimeConfirmationSessions < 1
            || p.RiskHistorySessions < 20)
        {
            throw new ArgumentException("Scales, thresholds and windows must be finite and within their supported domain.");
        }
    }

    private static void ValidateWeights(Dictionary<string, double>? weights, string[] names)
    {
        if (weights is null || !weights.Keys.Order().SequenceEqual(names.Order())
            || weights.Values.Any(x => !double.IsFinite(x) || x < 0) || Math.Abs(weights.Values.Sum() - 1) > 1e-10)
        {
            throw new ArgumentException("Weights must match the schema, be finite/nonnegative and sum to one.");
        }
    }

    private static IReadOnlyDictionary<string, double> Freeze(Dictionary<string, double> source) =>
        new ReadOnlyDictionary<string, double>(source.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
}
