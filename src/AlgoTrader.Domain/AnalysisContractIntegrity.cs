using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace AlgoTrader.Domain;

public static class AnalysisContractIntegrity
{
    public static AnalysisContext Canonicalize(AnalysisContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Require(Identity(context.RequestKey) && Identity(context.AlgorithmVersion) && Identity(context.TemporalPolicyVersion)
            && context.Horizon > 0 && context.HorizonUnit is "days" or "sessions" or "months"
            && context.TemporalMode is "StrictObservedAsOf" or "HistoricalReconstruction" && Hash(context.ConfigurationHash), "Invalid analysis context.");
        Require(context.Scope is { Length: > 0 and <= 100 } && context.Scope.All(Identity)
            && context.Scope.Distinct(StringComparer.Ordinal).Count() == context.Scope.Length, "Invalid or duplicated analysis scope.");
        Require(context.Inputs is { Length: <= 10000 } && context.Inputs.All(input => input is not null
            && input.Family is "document" or "macro" or "market" or "filing" or "agent-result" or "news-event"
            && Identity(input.VersionId) && Hash(input.ContentHash) && input.AvailableAtUtc <= context.AsOfUtc), "Invalid or future analysis source reference.");
        Require(context.Inputs.Select(input => (input.Family, input.VersionId)).Distinct().Count() == context.Inputs.Length,
            "Duplicate analysis source version.");
        return context with
        {
            AsOfUtc = context.AsOfUtc.ToUniversalTime(),
            ConfigurationHash = context.ConfigurationHash.ToUpperInvariant(),
            Scope = context.Scope.OrderBy(value => value, StringComparer.Ordinal).ToArray(),
            Inputs = context.Inputs.Select(input => input with
            {
                ContentHash = input.ContentHash.ToUpperInvariant(),
                AvailableAtUtc = input.AvailableAtUtc.ToUniversalTime()
            }).OrderBy(input => input.Family, StringComparer.Ordinal).ThenBy(input => input.VersionId, StringComparer.Ordinal).ToArray()
        };
    }

    public static AgentResultEnvelope Canonicalize(AgentResultEnvelope result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var context = Canonicalize(result.Context);
        Require(Identity(result.Id) && result.Agent is "Macro" or "Equity" or "News" or "Risk" or "Aggregation"
            && result.Status is "complete" or "partial" or "unavailable" or "failed"
            && Identity(result.PayloadSchema) && result.PayloadSchema.StartsWith(result.Agent + "/", StringComparison.Ordinal)
            && result.RecordedAtUtc >= context.AsOfUtc, "Invalid analysis result envelope.");
        Require(result.Reasons is { Length: <= 100 } && result.Reasons.All(reason => !string.IsNullOrWhiteSpace(reason) && reason.Length <= 4000)
            && (result.Status == "complete" || result.Reasons.Length > 0), "Incomplete outputs require bounded reasons.");
        Require(result.Status != "complete" || context.Inputs.Length > 0, "Complete analysis needs declared input versions.");
        Require(result.ParentResultIds is { Length: <= 100 } && result.ParentResultIds.All(Identity)
            && !result.ParentResultIds.Contains(result.Id, StringComparer.Ordinal)
            && result.ParentResultIds.Distinct(StringComparer.Ordinal).Count() == result.ParentResultIds.Length, "Invalid or cyclic result dependency.");
        Require(result.PayloadJson is { Length: > 0 and <= 1000000 }, "Invalid result payload size.");
        try
        {
            using var payload = JsonDocument.Parse(result.PayloadJson);
            Require(payload.RootElement.ValueKind == JsonValueKind.Object, "The specialist payload must be an object.");
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("Invalid specialist payload JSON.", exception);
        }
        return result with
        {
            Context = context,
            RecordedAtUtc = result.RecordedAtUtc.ToUniversalTime(),
            Reasons = result.Reasons.ToArray(),
            ParentResultIds = result.ParentResultIds.OrderBy(value => value, StringComparer.Ordinal).ToArray()
        };
    }

    public static bool Compatible(AnalysisContext left, AnalysisContext right) =>
        left.AsOfUtc == right.AsOfUtc && left.Horizon == right.Horizon && left.HorizonUnit == right.HorizonUnit
        && left.TemporalMode == right.TemporalMode && left.TemporalPolicyVersion == right.TemporalPolicyVersion
        && left.Scope.SequenceEqual(right.Scope, StringComparer.Ordinal);

    private static bool Identity(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 300
        && value == value.Trim() && !value.Any(char.IsControl);
    private static bool Hash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    private static void Require([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new ArgumentException(message);
        }
    }
}
