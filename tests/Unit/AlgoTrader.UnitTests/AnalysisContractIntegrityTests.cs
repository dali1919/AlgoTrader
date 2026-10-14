using System.Text.Json;
using AlgoTrader.Domain;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class AnalysisContractIntegrityTests
{
    private static readonly DateTimeOffset Cutoff = new(2020, 1, 2, 0, 0, 0, TimeSpan.Zero);

    [TestCase("future")]
    [TestCase("horizon")]
    [TestCase("mode")]
    [TestCase("hash")]
    [TestCase("duplicate-scope")]
    public void Canonicalize_InvalidContext_RejectsRatherThanPublishingAUsableManifest(string failure)
    {
        var context = Context();
        context = failure switch
        {
            "future" => context with { Inputs = [context.Inputs[0] with { AvailableAtUtc = Cutoff.AddTicks(1) }] },
            "horizon" => context with { Horizon = 0 },
            "mode" => context with { TemporalMode = "implicit" },
            "hash" => context with { ConfigurationHash = "wrong" },
            _ => context with { Scope = ["SPY", "SPY"] }
        };

        Assert.Throws<ArgumentException>(() => AnalysisContractIntegrity.Canonicalize(context));
    }

    [TestCase("Macro")]
    [TestCase("Equity")]
    [TestCase("News")]
    [TestCase("Risk")]
    [TestCase("Aggregation")]
    public void Canonicalize_ValidSpecialistResult_PreservesTypedPayloadAndExplicitContext(string agent)
    {
        var result = new AgentResultEnvelope("result", agent, Context(), "complete", agent + "/1", "{\"value\":1,\"unit\":\"bps\"}",
            Cutoff.AddDays(1), [], []);

        var canonical = AnalysisContractIntegrity.Canonicalize(result);

        Assert.That(canonical.Context.AsOfUtc, Is.EqualTo(Cutoff));
        Assert.That(canonical.PayloadJson, Is.EqualTo(result.PayloadJson));
        Assert.That(JsonSerializer.Serialize(canonical), Does.Contain("RecordedAtUtc"));
    }

    [TestCase("agent")]
    [TestCase("status")]
    [TestCase("json")]
    [TestCase("partial-no-reason")]
    [TestCase("self-parent")]
    public void Canonicalize_InvalidResult_RejectsUnusableOrCyclicOutput(string failure)
    {
        var result = new AgentResultEnvelope("result", "News", Context(), "complete", "News/1", "{}", Cutoff, [], []);
        result = failure switch
        {
            "agent" => result with { Agent = "Unknown" },
            "status" => result with { Status = "maybe" },
            "json" => result with { PayloadJson = "invalid" },
            "partial-no-reason" => result with { Status = "partial" },
            _ => result with { ParentResultIds = ["result"] }
        };

        Assert.Throws<ArgumentException>(() => AnalysisContractIntegrity.Canonicalize(result));
    }

    private static AnalysisContext Context() => new("request", Cutoff, 5, "days", "HistoricalReconstruction", "v1", ["SPY"],
        [new("document", "document:extraction:1", new string('A', 64), Cutoff)], "method-v1", new string('B', 64));
}
