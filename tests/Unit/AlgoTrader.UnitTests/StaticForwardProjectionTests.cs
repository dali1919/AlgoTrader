using System.Text.Json;
using AlgoTrader.Prediction;

namespace AlgoTrader.UnitTests;

public sealed class StaticForwardProjectionTests
{
    [Test]
    public void Fit_ConditionalPastTable_ProjectsAmplitudeAndProbabilitiesAtCurrentBand()
    {
        var model = Fit(Observations());

        var result = StaticForwardProjector.Project(model, Request());

        Assert.That(result.ExpectedLogReturn, Is.EqualTo(0.04).Within(1e-12));
        Assert.That(result.Probabilities, Is.EqualTo(new[] { 0.0, 0.0, 1.0 }));
        Assert.That(result.ExpectedClass, Is.EqualTo(2));
        Assert.That(result.MostLikelyClass, Is.EqualTo(2));
        Assert.That(result.CellSupport, Is.EqualTo(30));
        Assert.That(result.TechnicalStateScore, Is.EqualTo(0.8));
        Assert.That(result.ReliabilityStatus, Is.EqualTo("NotEvaluated"));
    }

    [Test]
    public void Project_MeanAndModalClassDisagree_PreservesBothDecisions()
    {
        var rows = Enumerable.Range(0, 10).Select(i => Observation(i, i < 6 ? 0 : 0.10, 0.8)).ToArray();
        var model = Fit(rows);

        var result = StaticForwardProjector.Project(model, Request());

        Assert.That(result.ExpectedClass, Is.EqualTo(2));
        Assert.That(result.MostLikelyClass, Is.EqualTo(1));
        Assert.That(result.Probabilities, Is.EqualTo(new[] { 0.0, 0.6, 0.4 }));
        Assert.That(result.DispersionNormalizedReturn, Is.GreaterThan(0));
    }

    [Test]
    public void Project_LowSupportOrMissingCore_ExposesPriorAndAbstains()
    {
        var model = Fit(Observations(), Options() with { MinimumCellSupport = 100 });

        var sparse = StaticForwardProjector.Project(model, Request());
        var missing = StaticForwardProjector.Project(model, Request() with { CoreFactorsAvailable = false });

        Assert.That(sparse.UsedFeature, Is.EqualTo("AssetFrequency"));
        Assert.That(sparse.Reasons, Does.Contain("LowCellSupport"));
        Assert.That(sparse.ProjectedClass, Is.Null);
        Assert.That(sparse.Probabilities, Is.EqualTo(sparse.PriorProbabilities));
        Assert.That(missing.Reasons, Does.Contain("MissingCoreFactors"));
        Assert.That(missing.ProjectedClass, Is.Null);
    }

    [Test]
    public void Fit_FutureImmatureOrInconsistentOutcome_RejectsLeakage()
    {
        var rows = Observations();
        var cutoffs = Limits();

        Assert.Throws<ArgumentException>(() => StaticForwardTableFitter.Fit(rows.Append(rows[0] with
        {
            OutcomeKnownAt = cutoffs["A"]
        }).ToArray(), cutoffs, TrainingAsOf(), Options()));
        Assert.Throws<ArgumentException>(() => Fit(rows.Select((row, i) => i == 0 ? row with { Outcome = 2 } : row).ToArray()));
        Assert.Throws<ArgumentException>(() => Fit(rows.Select((row, i) => i == 0 ? row with { ForwardLogReturn = null } : row).ToArray()));
        Assert.Throws<ArgumentException>(() => StaticForwardProjector.Project(Fit(rows), Request() with { AsOf = TrainingAsOf() }));
    }

    [Test]
    public void Fit_UnlabelledTail_IsExcludedAndCannotChangePastTable()
    {
        var rows = Observations();
        var tail = Observation(1100, 0, 0.8) with { Outcome = null, OutcomeKnownAt = null, ForwardLogReturn = null };

        var withTail = Fit(rows.Append(tail).ToArray());
        var mutated = Fit(rows.Append(tail with { StateScore = -0.8, MomentumScore = -0.8 }).ToArray());

        Assert.That(withTail.UnlabelledRowsExcluded, Is.EqualTo(1));
        Assert.That(mutated.Id, Is.EqualTo(withTail.Id));
        Assert.That(StaticForwardProjector.Project(withTail, Request()).Probabilities,
            Is.EqualTo(StaticForwardProjector.Project(Fit(rows), Request()).Probabilities));
    }

    [Test]
    public void Fit_JsonReloadAndObservationOrder_PreservesVersionedArtifact()
    {
        var model = Fit(Observations());
        var restored = JsonSerializer.Deserialize<StaticForwardModel>(JsonSerializer.Serialize(model))
            ?? throw new InvalidOperationException();
        var reordered = Fit(Observations().Reverse().ToArray());

        Assert.That(restored.Id, Is.EqualTo(model.Id));
        Assert.That(reordered.Id, Is.EqualTo(model.Id));
        Assert.That(StaticForwardProjector.Project(restored, Request()).ExpectedLogReturn,
            Is.EqualTo(StaticForwardProjector.Project(model, Request()).ExpectedLogReturn));
        var altered = JsonSerializer.Serialize(model).Replace("\"Count\":90", "\"Count\":91", StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => JsonSerializer.Deserialize<StaticForwardModel>(altered));
    }

    [TestCase("Momentum")]
    [TestCase("MomentumChange")]
    [TestCase("StateScoreAndRegime")]
    [TestCase("AssetFrequency")]
    public void Fit_PredeclaredFeatureVariants_ProduceValidThreeClassDistributions(string feature)
    {
        var model = Fit(Observations(), Options() with { Feature = feature });

        var result = StaticForwardProjector.Project(model, Request());

        Assert.That(result.Probabilities.Sum(), Is.EqualTo(1).Within(1e-12));
        Assert.That(result.Probabilities.All(p => p is >= 0 and <= 1), Is.True);
        Assert.That(result.ModelId, Is.EqualTo(model.Id));
    }

    [Test]
    public void Fit_Shrinkage_UsesSameMixtureForMeanAndProbabilities()
    {
        var model = Fit(Observations(), Options() with { BinPriorStrength = 30 });

        var result = StaticForwardProjector.Project(model, Request());

        Assert.That(result.Probabilities, Is.EqualTo(new[] { 1.0 / 6, 1.0 / 6, 2.0 / 3 }).Within(1e-12));
        Assert.That(result.ExpectedNormalizedReturn, Is.EqualTo(1).Within(1e-12));
        Assert.That(result.CellSupport, Is.EqualTo(30));
        Assert.That(result.AssetSupport, Is.EqualTo(90));
    }

    [Test]
    public void Fit_InvalidOptionsAndValidationEvidence_RejectsUnsafeArtifacts()
    {
        Assert.Throws<ArgumentException>(() => Fit(Observations(), Options() with { BinPriorStrength = -1 }));
        Assert.Throws<ArgumentException>(() => Fit(Observations(), Options() with { ProtocolFingerprint = "unknown" }));
        Assert.Throws<ArgumentException>(() => StaticForwardProjector.Project(Fit(Observations()), Request() with { LogHalfWidth = double.NaN }));
        Assert.Throws<ArgumentException>(() => StaticForwardProjector.Project(Fit(Observations()), Request() with { ProtocolFingerprint = new string('B', 64) }));
        var evidence = new StaticForwardValidationEvidence(DateTimeOffset.UnixEpoch, TrainingAsOf(), TrainingAsOf(),
            10, 0.4, 0.5, 1, 1, "PastValidation");
        Assert.Throws<ArgumentException>(() => StaticForwardTableFitter.Fit(Observations(), Limits(), TrainingAsOf(), Options(), evidence));
    }

    [Test]
    public void Project_UnseenAsset_ExposesGlobalFallbackAndZeroRealAssetSupport()
    {
        var model = Fit(Observations());

        var result = StaticForwardProjector.Project(model, Request() with { AssetId = "Unknown" });

        Assert.That(result.AssetSupport, Is.Zero);
        Assert.That(result.GlobalSupport, Is.EqualTo(90));
        Assert.That(result.UsedFeature, Is.EqualTo("AssetFrequency"));
        Assert.That(result.Reasons, Does.Contain("LowAssetSupport"));
        Assert.That(result.ProjectedClass, Is.Null);
        Assert.That(result.Probabilities, Is.EqualTo(new[] { 1.0 / 3, 1.0 / 3, 1.0 / 3 }).Within(1e-12));
    }

    [Test]
    public void Fit_CompletedPastValidation_ReportsMetricsWithoutChangingForecast()
    {
        var evidence = new StaticForwardValidationEvidence(DateTimeOffset.UnixEpoch.AddDays(80),
            DateTimeOffset.UnixEpoch.AddDays(90), DateTimeOffset.UnixEpoch.AddDays(95), 20, 0.4, 0.5, 0.8, 0.9, "ExploratoryPastSelection");
        var model = StaticForwardTableFitter.Fit(Observations(), Limits(), TrainingAsOf(), Options(), evidence);

        var result = StaticForwardProjector.Project(model, Request());
        var withoutEvidence = StaticForwardProjector.Project(Fit(Observations()), Request());

        Assert.That(result.ReliabilityStatus, Is.EqualTo("RetrospectiveInnerValidation"));
        Assert.That(result.HistoricalReliability, Is.EqualTo(evidence));
        Assert.That(result.Probabilities, Is.EqualTo(withoutEvidence.Probabilities));
    }

    [Test]
    public void Fit_AssetAndCellShrinkage_UsesSameParentMomentsAtBothLevels()
    {
        var rows = Enumerable.Range(0, 30).Select(i => Observation(i, 0.02, 0.8))
            .Concat(Enumerable.Range(0, 30).Select(i => Observation(i, -0.02, -0.8) with { AssetId = "B" })).ToArray();
        var limits = Limits();
        limits["B"] = limits["A"];
        var model = StaticForwardTableFitter.Fit(rows, limits, TrainingAsOf(), Options() with
        {
            BinPriorStrength = 30, AssetPriorStrength = 30
        });

        var result = StaticForwardProjector.Project(model, Request());

        Assert.That(result.PriorProbabilities, Is.EqualTo(new[] { 0.25, 0, 0.75 }).Within(1e-12));
        Assert.That(result.Probabilities, Is.EqualTo(new[] { 0.125, 0, 0.875 }).Within(1e-12));
        Assert.That(result.ExpectedNormalizedReturn, Is.EqualTo(1.5).Within(1e-12));
        Assert.That(result.AssetSupport, Is.EqualTo(30));
        Assert.That(result.GlobalSupport, Is.EqualTo(60));
    }

    [Test]
    public void Fit_MissingConditionalFeature_UsesPriorWithoutFabricatingSupport()
    {
        var rows = Observations().Select(row => row with { MomentumChangeScore = null }).ToArray();
        var model = Fit(rows, Options() with { Feature = "MomentumChange" });

        var result = StaticForwardProjector.Project(model, Request() with { MomentumChangeScore = null });

        Assert.That(result.CellSupport, Is.Zero);
        Assert.That(result.Reasons, Does.Contain("MissingConditionalFeature"));
        Assert.That(result.Probabilities, Is.EqualTo(result.PriorProbabilities));
        Assert.That(result.ProjectedClass, Is.Null);
    }

    [Test]
    public void Construct_InvalidProbabilityCountsOrMoments_RejectsMalformedStatistics()
    {
        Assert.Throws<ArgumentException>(() => new StaticForwardMoments(3, [-1, 1, 3], 0, 1));
        Assert.Throws<ArgumentException>(() => new StaticForwardMoments(3, [1, 1], 0, 1));
        Assert.Throws<ArgumentException>(() => new StaticForwardMoments(3, [1, 1, 1], double.NaN, 1));
        Assert.Throws<ArgumentException>(() => new StaticForwardMoments(3, [1, 1, 1], 4, 1));
    }

    [Test]
    public void Construct_InconsistentAssetClassHierarchy_RejectsEvenWithRecomputedIdentity()
    {
        var model = Fit(Observations());
        var json = JsonSerializer.Serialize(model).Replace("\"Id\":\"" + model.Id + "\"", "\"Id\":\"\"", StringComparison.Ordinal)
            .Replace("\"Assets\":{\"A\":{\"Count\":90,\"ClassCounts\":[30,30,30]",
                "\"Assets\":{\"A\":{\"Count\":90,\"ClassCounts\":[31,29,30]", StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() => JsonSerializer.Deserialize<StaticForwardModel>(json));
    }

    [Test]
    public void Project_GlobalSupportBelowConfiguredMinimum_IncludesGlobalSupportRisk()
    {
        var model = Fit(Observations(), Options() with { MinimumGlobalSupport = 1000 });

        var result = StaticForwardProjector.Project(model, Request());

        Assert.That(result.Reasons, Does.Contain("LowGlobalSupport"));
        Assert.That(result.LowSupportRisk, Is.EqualTo(0.91).Within(1e-12));
    }

    private static StaticForwardModel Fit(StaticForwardObservation[] rows, StaticForwardOptions? options = null) =>
        StaticForwardTableFitter.Fit(rows, Limits(), TrainingAsOf(), options ?? Options());

    private static Dictionary<string, DateTimeOffset> Limits() => new() { ["A"] = DateTimeOffset.UnixEpoch.AddDays(1000) };
    private static DateTimeOffset TrainingAsOf() => DateTimeOffset.UnixEpoch.AddDays(1001);
    private static StaticForwardOptions Options() => new()
    {
        ProtocolFingerprint = new string('A', 64), BinPriorStrength = 0, AssetPriorStrength = 0,
        MinimumCellSupport = 2, MinimumAssetSupport = 1
    };
    private static StaticForwardRequest Request() => new("A", DateTimeOffset.UnixEpoch.AddDays(1100), 0.8, 0.8,
        "Bull", 0.02, true, 0.8, new string('A', 64));
    private static StaticForwardObservation[] Observations() => Enumerable.Range(0, 90).Select(i =>
        Observation(i, (i % 3 - 1) * 0.02, (i % 3 - 1) * 0.8)).ToArray();
    private static StaticForwardObservation Observation(int i, double forward, double score) => new("A",
        DateTimeOffset.UnixEpoch.AddDays(i), DateTimeOffset.UnixEpoch.AddDays(i + 5), score, score,
        score > 0 ? "Bull" : score < 0 ? "Bear" : "Sideways", 0.01, forward,
        forward < -0.01 ? 0 : forward > 0.01 ? 2 : 1, true, score);
}
