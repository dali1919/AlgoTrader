using System.Text.Json;
using AlgoTrader.Aggregation;
using AlgoTrader.Domain;

namespace AlgoTrader.UnitTests;

[TestFixture]
public sealed class AggregationServiceTests
{
    private static readonly DateTimeOffset Cutoff = new(2025, 1, 10, 0, 0, 0, TimeSpan.Zero);
    private static readonly string Hash = new('A', 64);

    [Test]
    public void Calculate_CompleteOpposedDomains_KeepsRiskGuardrailAndConflicts()
    {
        var service = new DeterministicAggregationService(Options());
        var parents = new[] { Parent("Macro", 1), Parent("Equity", -1), Parent("News", 1), Parent("Risk", 1) };

        var result = service.Calculate(Context(), parents, []);

        Assert.Multiple(() =>
        {
            Assert.That(result.Coverage, Is.EqualTo(1));
            Assert.That(result.StressScore, Is.EqualTo(100));
            Assert.That(result.RiskGuardrail, Is.EqualTo(100));
            Assert.That(result.Conflicts, Does.Contain("opposed-domain-pressures:do-not-net-away"));
            Assert.That(result.Scenarios, Does.Contain("joint-macro-news-shock:qualitative-only"));
            Assert.That(result.Scenarios, Does.Contain("risk-intensity-guardrail"));
        });
    }

    [Test]
    public void Calculate_MissingSpecialists_PreservesDenominatorAndWithholdsCompleteScore()
    {
        var result = new DeterministicAggregationService(Options()).Calculate(Context(), [Parent("Macro", 1)], []);

        Assert.Multiple(() =>
        {
            Assert.That(result.Coverage, Is.EqualTo(0.25));
            Assert.That(result.ObservedStressContribution, Is.EqualTo(25));
            Assert.That(result.StressScore, Is.Null);
            Assert.That(result.MissingAgents, Is.EquivalentTo(new[] { "Equity", "News", "Risk" }));
        });
    }

    [Test]
    public void Calculate_EqualBaselineIntervals_RetainsTrendLineage()
    {
        var current = Parent("Macro", -0.5);
        var baseline = Parent("Macro", 0.5, 1);
        var previous = Parent("Macro", 0.5, 2);

        var result = new DeterministicAggregationService(Options()).Calculate(Context(), [current], [baseline, previous]);

        Assert.That(result.Parameters[0].TrendShift, Is.EqualTo(100));
        Assert.That(result.Parameters[0].ResultIds, Is.EqualTo(new[] { current.Id, baseline.Id, previous.Id }));
    }

    [Test]
    public void Calculate_UnequalBaselineIntervals_DoesNotInventAcceleration()
    {
        var result = new DeterministicAggregationService(Options()).Calculate(Context(), [Parent("Macro", 0.5)],
            [Parent("Macro", 0.25, 1), Parent("Macro", -0.25, 3)]);

        Assert.That(result.Parameters[0].TrendShift, Is.Null);
        Assert.That(result.Parameters[0].Reasons, Does.Contain("unequal-baseline-spacing:trend-unavailable"));
    }

    [Test]
    public void Calculate_WrongMetricUnit_RejectsNumericallySimilarValue()
    {
        var parent = Parent("Macro", 1) with { PayloadJson = JsonSerializer.Serialize(new { Metrics = new[] { new AnalysisMetric("shock", 1, "basis_points", "fixture") } }) };

        Assert.Throws<ArgumentException>(() => new DeterministicAggregationService(Options()).Calculate(Context(), [parent], []));
    }

    [Test]
    public void Calculate_IncompatibleOrDuplicatedParents_RejectsAggregation()
    {
        var parent = Parent("Macro", 1);
        var service = new DeterministicAggregationService(Options());

        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() => service.Calculate(Context(), [parent, parent], []));
            Assert.Throws<ArgumentException>(() => service.Calculate(Context(), [parent with { Context = parent.Context with { Horizon = 21 } }], []));
            Assert.Throws<ArgumentException>(() => service.Calculate(Context() with { Scope = ["OTHER"] }, [parent], []));
            Assert.Throws<ArgumentException>(() => service.Calculate(Context(), [parent], [parent]));
            Assert.Throws<ArgumentException>(() => service.Calculate(Context(), [parent], [Parent("Macro", 1, 1) with { Context = Context() with { AsOfUtc = Cutoff.AddDays(-1), AlgorithmVersion = "other" } }]));
        });
    }

    [Test]
    public void Calculate_UnavailableOrNullMetric_DoesNotConvertFailureToZero()
    {
        var unavailable = Parent("Macro", 1) with { Status = "unavailable", Reasons = ["no-data"] };
        var result = new DeterministicAggregationService(Options()).Calculate(Context(), [unavailable, Parent("Equity", null)], []);

        Assert.That(result.Coverage, Is.Zero);
        Assert.That(result.StressScore, Is.Null);
    }

    [Test]
    public void Calculate_NewsFindings_CountsDocumentsNotPassages()
    {
        var options = new AggregationOptions { Parameters = [new("News", "sentiment", "lexical-or-model-score[-1,1]", 0, 1)] };
        var news = Parent("News", 0) with
        {
            PayloadJson = JsonSerializer.Serialize(new
            {
                Findings = new[] { new { DocumentVersionId = "a", Sentiment = 1.0 }, new { DocumentVersionId = "a", Sentiment = 1.0 }, new { DocumentVersionId = "b", Sentiment = -1.0 } }
            })
        };

        var result = new DeterministicAggregationService(options).Calculate(Context(), [news], []);

        Assert.That(result.Parameters.Single().Value, Is.Zero);
        Assert.That(result.Parameters.Single().EventProbability, Is.Null);
    }

    [Test]
    public void Calculate_RiskMultiAssetVolatility_UsesHighestVerifiedStress()
    {
        var options = new AggregationOptions { Parameters = [new("Risk", "annualized-volatility", "fraction/year^0.5", 0, 1)] };
        var risk = Parent("Risk", 0) with { PayloadJson = JsonSerializer.Serialize(new { Metrics = new[]
        {
            new AnalysisMetric("SPY.annualized-volatility", 0.2, "fraction/year^0.5", "sample"),
            new AnalysisMetric("QQQ.annualized-volatility", 0.9, "fraction/year^0.5", "sample")
        } }) };

        var result = new DeterministicAggregationService(options).Calculate(Context(), [risk], []);

        Assert.That(result.RiskGuardrail, Is.EqualTo(90));
    }

    [Test]
    public void Calculate_ExplicitProbabilityMetric_ProducesExpectedIntensityNotConfidence()
    {
        var options = new AggregationOptions { Parameters = [new("News", "shock", "units", 0, 1, ProbabilityMetric: "crisis.probability")] };
        var news = Parent("News", 1) with { PayloadJson = JsonSerializer.Serialize(new { Metrics = new[]
        {
            new AnalysisMetric("shock", 1, "units", "event-model"),
            new AnalysisMetric("crisis.probability", 0.9, "probability[0,1]", "explicit-model-probability")
        } }) };

        var result = new DeterministicAggregationService(options).Calculate(Context(), [news], []);

        Assert.That(result.Parameters.Single().Score, Is.EqualTo(90));
    }

    [Test]
    public async Task AggregateAsync_CanceledToken_StopsComputation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAsync<OperationCanceledException>(() => new DeterministicAggregationService(Options()).AggregateAsync(Context(), [Parent("Macro", 1)], cancellation.Token));
        var result = await new DeterministicAggregationService(Options()).AggregateAsync(Context(), [Parent("Macro", 1)], CancellationToken.None);
        Assert.That(result.Parameters, Has.Length.EqualTo(4));
    }

    [Test]
    public void Validate_DuplicatedOrInvalidScoringPolicy_RejectsConfiguration()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() => new AggregationOptions { Parameters = [] }.Validate());
            Assert.Throws<ArgumentException>(() => new AggregationOptions { RiskGuardrailThreshold = 101 }.Validate());
            Assert.Throws<ArgumentException>(() => new AggregationOptions { Parameters = [new("Macro", "x", "units", 0, 1), new("Macro", "x", "units", 0, 1)] }.Validate());
            Assert.Throws<ArgumentException>(() => ParameterScorer.Calculate(new("Macro", "x", "units", 0, 1), 1, eventProbability: 0.5));
            Assert.Throws<ArgumentException>(() => ParameterScorer.Calculate(new("Macro", "x", "units", 0, 1), 1, previousBaseline: 1));
        });
        new AggregationOptions().Validate();
    }

    [Test]
    public void Calculate_ProbabilityWithoutMethodProvenance_RejectsUnsupportedLikelihood()
    {
        var options = new AggregationOptions { Parameters = [new("Macro", "shock", "units", 0, 1, ProbabilityMetric: "event.probability")] };
        var parent = Parent("Macro", 1) with { PayloadJson = JsonSerializer.Serialize(new { Metrics = new[]
        {
            new AnalysisMetric("shock", 1, "units", "event-model"),
            new AnalysisMetric("event.probability", 0.9, "probability[0,1]", "")
        } }) };

        Assert.Throws<ArgumentException>(() => new DeterministicAggregationService(options).Calculate(Context(), [parent], []));
    }

    private static AggregationOptions Options() => new()
    {
        Parameters = [new("Macro", "shock", "units", 0, 1), new("Equity", "shock", "units", 0, 1), new("News", "shock", "units", 0, 1), new("Risk", "shock", "units", 0, 1)]
    };

    private static AnalysisContext Context() => new("aggregation-test", Cutoff, 20, "days", "StrictObservedAsOf", "native-source-v1",
        ["SPY"], [new("market", "fixture", Hash, Cutoff.AddDays(-10))], "fixture-v1", Hash);

    private static AgentResultEnvelope Parent(string agent, double? value, int daysAgo = 0) => new(agent + "-" + daysAgo, agent,
        Context() with { RequestKey = agent + "-context-" + daysAgo, AsOfUtc = Cutoff.AddDays(-daysAgo) }, "complete", agent + "/2",
        JsonSerializer.Serialize(new { Metrics = new[] { new AnalysisMetric("shock", value, "units", "fixture") } }), Cutoff.AddDays(1), [], []);
}
