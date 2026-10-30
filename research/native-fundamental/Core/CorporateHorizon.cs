using System.Text.Json;
using AlgoTrader.Technical.ML;

namespace NativeFundamental;

public static class CorporateHorizon
{
    public static TechnicalTrendProtocol Resolve(JsonElement specification, string? horizon)
    {
        var id = specification.GetProperty("id").GetString();
        if (id == "native-short-corporate-ablation-v1" && horizon is null or "Short")
        {
            return new("Short", 5, [-.03, -.01, .01, .03]);
        }
        if (id == "native-medium-long-corporate-ablation-v1")
        {
            TechnicalTrendProtocol protocol = horizon switch
            {
                "Medium" => new("Medium", 63, [-.15, -.05, .05, .15]),
                "Long" => new("Long", 252, [-.30, -.10, .10, .30]),
                _ => throw new ArgumentException("The multi-horizon protocol requires an explicit Medium or Long target.")
            };
            if (specification.TryGetProperty("horizons", out var definitions))
            {
                var matches = definitions.EnumerateArray().Where(item => item.GetProperty("name").GetString() == horizon).ToArray();
                if (matches.Length != 1 || matches[0].GetProperty("horizonSessions").GetInt32() != protocol.HorizonSessions
                    || !matches[0].GetProperty("boundaries").EnumerateArray().Select(value => value.GetDouble()).SequenceEqual(protocol.Boundaries)
                    || matches[0].GetProperty("blockSessions").GetInt32() != protocol.HorizonSessions)
                {
                    throw new ArgumentException("Registered horizon lengths, class boundaries and uncertainty blocks must match the native target.");
                }
            }
            return protocol;
        }
        throw new ArgumentException("The registered corporate study protocol is unsupported.");
    }

    public static string Status(TechnicalMlSplit split) => split.Test.Length == 0 ? "NoMatureLabels" : "Evaluable";

    public static void RequireTarget(AugmentedModel model, TechnicalTrendProtocol? expected)
    {
        if (model.TargetId is null && (model.HorizonSessions != 0 || expected is not null)
            || model.TargetId is not null && (expected is null || model.TargetId != expected.TargetId || model.HorizonSessions != expected.HorizonSessions))
        {
            throw new ArgumentException("An explicit matching horizon/target is required for a target-bound model; legacy Short identities stay unchanged.");
        }
    }
}
