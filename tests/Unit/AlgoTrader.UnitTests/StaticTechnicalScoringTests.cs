using AlgoTrader.Prediction;

namespace AlgoTrader.UnitTests;

public sealed class StaticTechnicalScoringTests
{
    [Test]
    public void Score_FlatPrices_ReportsNeutralWithoutDirectionalConfidence()
    {
        var bars = Bars(flat: true);

        var result = Service().Score("A", bars[^1].AvailableAt, bars);

        Assert.That(result.Score, Is.Zero.Within(1e-12));
        Assert.That(result.Confidence, Is.Zero.Within(1e-12));
        Assert.That(result.Variables["Rsi14"].RawValue, Is.EqualTo(50));
        Assert.That(result.Variables["Atr14"].Score, Is.Zero);
        Assert.That(result.Factors["Structure"].Score, Is.Null);
    }

    [Test]
    public void Score_RisingPrices_ProducesBoundedBullishFactorsAndConfigurableWeights()
    {
        var bars = Bars();
        var config = new StaticTechnicalConfiguration();
        config.FactorWeights["Bull"] = new() { ["Trend"] = 0.7, ["Momentum"] = 0.1, ["Volume"] = 0.1, ["Structure"] = 0.1 };

        var result = Service(config).Score("A", bars[^1].AvailableAt, bars);

        Assert.That(result.Factors["Trend"].Score, Is.GreaterThan(0));
        Assert.That(result.Factors["Momentum"].Score, Is.GreaterThan(0));
        Assert.That(result.Regime, Is.EqualTo("Bull"));
        Assert.That(result.Factors["Trend"].ConfiguredWeight, Is.EqualTo(0.7));
        Assert.That(result.Factors.Values.Where(f => f.Score.HasValue).Sum(f => f.EffectiveWeight), Is.EqualTo(1).Within(1e-12));
        Assert.That(result.Variables.Values.Where(v => v.Score.HasValue).All(v => v.Score is >= -1 and <= 1), Is.True);
    }

    [Test]
    public void Score_FutureMutationAndPriceRescaling_PreservesPastSignal()
    {
        var bars = Bars();
        var asOf = bars[649].AvailableAt;
        var mutation = bars.Select((b, i) => i > 649 ? b with { Close = b.Close * 5, High = b.High * 5, Low = b.Low * 5 } : b).ToArray();
        var scaled = bars.Select(b => b with { Close = b.Close * 7, High = b.High * 7, Low = b.Low * 7 }).ToArray();

        var baseline = Service().Score("A", asOf, bars);
        var changed = Service().Score("A", asOf, mutation);
        var resized = Service().Score("A", asOf, scaled);

        Assert.That(changed.Score, Is.EqualTo(baseline.Score));
        Assert.That(changed.SnapshotId, Is.EqualTo(baseline.SnapshotId));
        Assert.That(resized.Score, Is.EqualTo(baseline.Score).Within(1e-10));
        Assert.That(resized.Confidence, Is.EqualTo(baseline.Confidence).Within(1e-8));
    }

    [Test]
    public void Score_UnqualifiedVolume_ExcludesRatherThanImputingNeutral()
    {
        var bars = Bars().Select(b => b with { VolumeQualified = false }).ToArray();

        var result = Service().Score("A", bars[^1].AvailableAt, bars);

        Assert.That(result.Factors["Volume"].Score, Is.Null);
        Assert.That(result.Factors["Volume"].Reason, Is.EqualTo("UnqualifiedOrMissingVolume"));
        Assert.That(result.Coverage, Is.LessThan(1));
    }

    [Test]
    public void Score_ShortHistoryAndStaleData_AbstainsWithReason()
    {
        var bars = Bars().Take(100).ToArray();

        var result = Service().Score("A", bars[^1].AvailableAt.AddDays(20), bars);

        Assert.That(result.Factors["Trend"].Score, Is.Null);
        Assert.That(result.Status, Is.EqualTo("InsufficientData"));
        Assert.That(result.Reasons, Does.Contain("StaleData"));
    }

    [Test]
    public void Snapshot_MutatedConfigurationAndInvalidWeights_PreservesFrozenInputs()
    {
        var configuration = new StaticTechnicalConfiguration();
        var provider = new ConfiguredStaticTechnicalWeightProvider(configuration);
        var context = new StaticTechnicalContext("A", DateTimeOffset.UnixEpoch, "Bull");
        var before = provider.GetSnapshot(context);
        configuration.FactorWeights["Bull"]["Trend"] = 0.1;

        var after = provider.GetSnapshot(context);

        Assert.That(after.Id, Is.EqualTo(before.Id));
        Assert.That(after.FactorWeights["Trend"], Is.EqualTo(0.4));
        Assert.Throws<ArgumentException>(() => new ConfiguredStaticTechnicalWeightProvider(configuration));
        var bad = new StaticTechnicalConfiguration();
        bad.VariableWeights["Trend"]["Sma50Distance"] = double.NaN;
        Assert.Throws<ArgumentException>(() => new ConfiguredStaticTechnicalWeightProvider(bad));
    }

    [Test]
    public void Score_InvalidEvidenceOrFutureSnapshot_RejectsUnsafeInputs()
    {
        var bars = Bars();
        var invalid = bars.ToArray();
        invalid[600] = invalid[600] with { High = 1 };

        Assert.Throws<ArgumentException>(() => Service().Score("A", bars[^1].AvailableAt, invalid));
        Assert.Throws<ArgumentException>(() => Service().Score("A", bars[^1].AvailableAt, bars.Reverse().ToArray()));
        Assert.Throws<ArgumentException>(() => Service().Score("A", bars[^1].AvailableAt, bars.Select((b, i) => i == 10 ? b with { PriceConvention = "other" } : b).ToArray()));
        Assert.Throws<ArgumentException>(() => new StaticTechnicalScoringService(new FutureProvider()).Score("A", bars[^1].AvailableAt, bars));
    }

    [Test]
    public void Score_ConfirmedPivots_ReportsAvailabilityAfterThreeRightSessions()
    {
        var bars = Bars(waves: true);

        var result = Service().Score("A", bars[^1].AvailableAt, bars);

        Assert.That(result.Factors["Structure"].Score, Is.Not.Null);
        Assert.That(result.Pivots.All(p => p.AvailableAt >= p.Session.AddDays(3)), Is.True);
        Assert.That(result.Pivots.All(p => p.AvailableAt <= bars[^1].AvailableAt), Is.True);
    }

    [Test]
    public void Score_DecliningPrices_ProducesBearAndNegativeDirectionalFactors()
    {
        var bars = Bars().Select((b, i) => b with { Close = 300 - i * 0.2, High = 301 - i * 0.2, Low = 299 - i * 0.2 }).ToArray();

        var result = Service().Score("A", bars[^1].AvailableAt, bars);

        Assert.That(result.Regime, Is.EqualTo("Bear"));
        Assert.That(result.Factors["Trend"].Score, Is.LessThan(0));
        Assert.That(result.Factors["Momentum"].Score, Is.LessThan(0));
        Assert.That(result.Score, Is.LessThan(0));
    }

    [TestCase(true, 1.0)]
    [TestCase(false, -1.0)]
    public void Score_KnownSignedParticipation_ComputesExactObvAndVolumeTrend(bool rising, double expected)
    {
        var bars = Bars().Select((b, i) => b with
        {
            Close = rising ? 100 + i * 0.2 : 300 - i * 0.2,
            High = rising ? 101 + i * 0.2 : 301 - i * 0.2,
            Low = rising ? 99 + i * 0.2 : 299 - i * 0.2,
            Volume = i >= 680 ? 2000 : 1000
        }).ToArray();

        var result = Service().Score("A", bars[^1].AvailableAt, bars);

        Assert.That(result.Variables["AverageVolume20"].RawValue, Is.EqualTo(1950));
        Assert.That(result.Variables["RelativeVolume"].RawValue, Is.EqualTo(2000.0 / 1950));
        Assert.That(result.Variables["Obv20"].Score, Is.EqualTo(expected));
        Assert.That(result.Variables["VolumeTrend"].Score, Is.EqualTo(expected));
    }

    [Test]
    public void Score_ConstructedCrash_AbstainsRegardlessOfDirectionalScore()
    {
        var bars = Bars();
        var anchor = bars[694].Close;
        bars = bars.Select((b, i) => i >= 695 ? b with
        {
            Close = anchor * Math.Pow(0.9, i - 694),
            High = anchor * Math.Pow(0.9, i - 694) + 1,
            Low = anchor * Math.Pow(0.9, i - 694) - 1
        } : b).ToArray();

        var result = Service().Score("A", bars[^1].AvailableAt, bars);

        Assert.That(result.RiskRegime, Is.EqualTo("CrashStress"));
        Assert.That(result.Reasons, Does.Contain("CrashStress"));
        Assert.That(result.Status, Is.Not.EqualTo("EligibleForEvaluation"));
    }

    [Test]
    public void Score_WilderReferencePrices_MatchesRsiAndAtrAtFirstValidSession()
    {
        double[] prices = [44.34, 44.09, 44.15, 43.61, 44.33, 44.83, 45.10, 45.42, 45.84, 46.08, 45.89, 46.03, 45.61, 46.28, 46.28];
        var bars = Bars().Take(prices.Length).Select((b, i) => b with { Close = prices[i], High = prices[i] + 1, Low = prices[i] - 1 }).ToArray();

        var result = Service().Score("A", bars[^1].AvailableAt, bars);

        Assert.That(result.Variables["Rsi14"].RawValue, Is.EqualTo(70.46413502109705).Within(1e-10));
        Assert.That(result.Variables["Atr14"].RawValue, Is.EqualTo(2).Within(1e-12));
    }

    [Test]
    public void Score_ChangedInternalCoefficient_UsesExactConfiguredSlopeContribution()
    {
        var bars = Bars().Select((b, i) => b with { Close = 100 + i * 0.01, High = 101 + i * 0.01, Low = 99 + i * 0.01 }).ToArray();
        var config = new StaticTechnicalConfiguration();
        config.VariableWeights["Trend"] = new()
        {
            ["Sma50Distance"] = 0, ["Sma500Distance"] = 0, ["Sma50Slope"] = 0, ["Sma500Slope"] = 1
        };

        var result = Service(config).Score("A", bars[^1].AvailableAt, bars);

        Assert.That(result.Variables["Sma500Slope"].RawValue, Is.EqualTo(0.2).Within(1e-10));
        Assert.That(result.Factors["Trend"].Score, Is.EqualTo(0.1).Within(1e-10));
        Assert.That(result.WeightSnapshot.VariableWeights["Trend"]["Sma500Slope"], Is.EqualTo(1));
    }

    [Test]
    public void Score_UnconfirmedPivot_IsAbsentUntilThirdRightSession()
    {
        var bars = Bars(flat: true);
        bars[680] = bars[680] with { High = 105 };
        bars[690] = bars[690] with { High = 107 };

        var before = Service().Score("A", bars[692].AvailableAt, bars);
        var confirmed = Service().Score("A", bars[693].AvailableAt, bars);

        Assert.That(before.Pivots.Any(p => p.Session == bars[690].Session), Is.False);
        Assert.That(confirmed.Pivots.Single(p => p.Session == bars[690].Session).AvailableAt, Is.EqualTo(bars[693].AvailableAt));
        Assert.That(confirmed.Variables["HigherHigh"].Score, Is.GreaterThan(0));
    }

    [Test]
    public void Score_EmptyAndCloseOnlyHistory_PreservesMissingness()
    {
        var empty = Service().Score("A", DateTimeOffset.UnixEpoch, []);
        var bars = Bars().Select(b => b with { High = null, Low = null, OhlcQualified = false, PriceConvention = "CloseOnlyQualified-v1" }).ToArray();

        var closeOnly = Service().Score("A", bars[^1].AvailableAt, bars);

        Assert.That(empty.Score, Is.Null);
        Assert.That(empty.Status, Is.EqualTo("InsufficientData"));
        Assert.That(closeOnly.Factors["Trend"].Score, Is.Null);
        Assert.That(closeOnly.RiskLevel, Is.Null);
        Assert.That(closeOnly.Status, Is.EqualTo("InsufficientData"));
    }

    private static StaticTechnicalScoringService Service(StaticTechnicalConfiguration? configuration = null) =>
        new(new ConfiguredStaticTechnicalWeightProvider(configuration ?? new()));

    private static StaticTechnicalBar[] Bars(bool flat = false, bool waves = false) => Enumerable.Range(0, 700).Select(i =>
    {
        var close = flat ? 100 : 100 + i * 0.2 + (waves ? 3 * Math.Sin(i * 0.2) : 0);
        return new StaticTechnicalBar(DateTimeOffset.UnixEpoch.AddDays(i), DateTimeOffset.UnixEpoch.AddDays(i).AddHours(22),
            close, close + 1, close - 1, 1000, true, "SplitAdjustedOhlcAsOfDecision-v1", "test-feed", new string('A', 64), true);
    }).ToArray();

    private sealed class FutureProvider : IStaticTechnicalWeightProvider
    {
        public StaticTechnicalWeightSnapshot GetSnapshot(StaticTechnicalContext context) => new(
            "future", context.AsOf.AddDays(1), new StaticTechnicalConfiguration(), context.Regime);
    }
}
