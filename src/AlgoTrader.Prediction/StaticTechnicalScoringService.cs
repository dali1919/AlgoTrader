using System.Collections.ObjectModel;

namespace AlgoTrader.Prediction;

public sealed class StaticTechnicalScoringService
{
    private readonly IStaticTechnicalWeightProvider _weightProvider;

    public StaticTechnicalScoringService(IStaticTechnicalWeightProvider weightProvider)
    {
        _weightProvider = weightProvider ?? throw new ArgumentNullException(nameof(weightProvider));
    }

    public StaticTechnicalResult Score(string assetId, DateTimeOffset asOf, IReadOnlyList<StaticTechnicalBar> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (string.IsNullOrWhiteSpace(assetId))
        {
            throw new ArgumentException("An asset identity is required.", nameof(assetId));
        }
        var bars = history.Where(bar => bar.Session <= asOf && bar.AvailableAt <= asOf).ToArray();
        ValidateBars(bars);
        var initial = Snapshot(assetId, asOf, "Transition");
        var p = initial.Parameters;
        var prices = bars.Select(bar => bar.Close).ToArray();
        var atr = Atr(bars);
        var regime = Regime(prices, atr, p);
        var snapshot = Snapshot(assetId, asOf, regime);
        if (snapshot.Parameters != initial.Parameters)
        {
            throw new ArgumentException("Weight resolution must preserve parameters within a decision.");
        }
        var variables = BuildVariables(bars, atr, p);
        if (variables.Values.Any(variable => variable.RawValue.HasValue && !double.IsFinite(variable.RawValue.Value)
            || variable.Score.HasValue && !double.IsFinite(variable.Score.Value)))
        {
            throw new ArgumentException("Derived indicator values must remain finite.");
        }
        var pivots = Pivots(bars, p.PivotRadius);
        AddStructure(variables, pivots, bars, atr, p);
        var risk = Risk(bars, atr, p, snapshot.VariableWeights["Volatility"], variables);
        var factorScores = new Dictionary<string, double?>();
        foreach (var factor in snapshot.FactorWeights.Keys)
        {
            var weights = snapshot.VariableWeights[factor];
            factorScores[factor] = weights.Keys.All(name => variables[name].Score.HasValue)
                ? weights.Sum(pair => pair.Value * variables[pair.Key].Score!.Value) : null;
        }
        var coverage = snapshot.FactorWeights.Where(pair => factorScores[pair.Key].HasValue).Sum(pair => pair.Value);
        var factors = new Dictionary<string, StaticTechnicalFactor>();
        var quality = 0.0;
        foreach (var (name, weight) in snapshot.FactorWeights)
        {
            var score = factorScores[name];
            var effective = score.HasValue && coverage > 0 ? weight / coverage : 0;
            var factorQuality = score.HasValue ? 1.0 : 0.0;
            if (name == "Volume" && score.HasValue)
            {
                var rvol = variables["RelativeVolume"].RawValue ?? 0;
                factorQuality *= 0.5 + 0.5 * Math.Min(1, rvol);
            }
            var reason = score.HasValue ? null : snapshot.VariableWeights[name].Keys
                .Select(key => variables[key].Reason).FirstOrDefault(reason => reason is not null);
            factors[name] = new(score, weight, effective, effective * (score ?? 0), factorQuality, reason);
            quality += effective * factorQuality;
        }
        factors["Volatility"] = new(risk.HasValue ? 0 : null, 0, 0, 0, risk.HasValue ? 1 : 0,
            risk.HasValue ? null : "RiskContextUnavailable");
        var mean = factors.Values.Sum(factor => factor.Contribution);
        var strength = factors.Values.Sum(factor => factor.EffectiveWeight * Math.Abs(factor.Score ?? 0));
        var variance = factors.Values.Sum(factor => factor.EffectiveWeight * Math.Pow((factor.Score ?? 0) - mean, 2));
        var agreement = 1 - Math.Min(1, Math.Sqrt(variance));
        var positive = factors.Values.Sum(factor => factor.EffectiveWeight * Math.Max(factor.Score ?? 0, 0));
        var negative = factors.Values.Sum(factor => factor.EffectiveWeight * Math.Max(-(factor.Score ?? 0), 0));
        var contradiction = strength == 0 ? 0 : 2 * Math.Min(positive, negative) / strength;
        var volatilityReliability = risk.HasValue
            ? 1 - p.RiskPenaltyMaximum * Math.Clamp((risk.Value - p.RiskHighThreshold) / (1 - p.RiskHighThreshold), 0, 1) : 0;
        var confidence = 100 * coverage * quality * strength * agreement * volatilityReliability;
        var stress = Crash(prices, p);
        var riskRegime = stress ? "CrashStress" : risk >= p.RiskHighThreshold ? "HighVolatility" : risk.HasValue ? "Normal" : "Unknown";
        var reasons = new List<string>();
        var insufficient = coverage < p.MinimumCoverage || !factorScores["Trend"].HasValue || !factorScores["Momentum"].HasValue;
        if (insufficient)
        {
            reasons.Add("InsufficientFactorCoverage");
        }
        if (bars.Length == 0 || (asOf - bars[^1].Session).TotalDays > p.MaximumDataAgeDays)
        {
            reasons.Add("StaleData");
        }
        if (!risk.HasValue)
        {
            reasons.Add("RiskContextUnavailable");
        }
        if (confidence < p.MinimumConfidence)
        {
            reasons.Add("LowConfidence");
        }
        if (stress)
        {
            reasons.Add("CrashStress");
        }
        var status = insufficient ? "InsufficientData" : reasons.Count > 0 ? "Abstain" : "EligibleForEvaluation";
        return new(assetId, asOf, bars.Length == 0 ? null : bars.Max(bar => bar.AvailableAt), snapshot, snapshot.Id, snapshot.SourceVersion,
            snapshot.AvailableAt, regime, riskRegime, coverage > 0 ? Clip(mean) : null, confidence, coverage,
            strength, agreement, contradiction, quality, risk, status, reasons.AsReadOnly(),
            new ReadOnlyDictionary<string, StaticTechnicalVariable>(variables),
            new ReadOnlyDictionary<string, StaticTechnicalFactor>(factors), pivots.AsReadOnly());
    }

    private StaticTechnicalWeightSnapshot Snapshot(string assetId, DateTimeOffset asOf, string regime)
    {
        var snapshot = _weightProvider.GetSnapshot(new(assetId, asOf, regime));
        if (snapshot is null || snapshot.AvailableAt > asOf)
        {
            throw new ArgumentException("A point-in-time weight snapshot must be available by the decision timestamp.");
        }
        return snapshot;
    }

    private static Dictionary<string, StaticTechnicalVariable> BuildVariables(StaticTechnicalBar[] bars, double?[] atr,
        StaticTechnicalParameters p)
    {
        var variables = new Dictionary<string, StaticTechnicalVariable>(StringComparer.Ordinal);
        var c = bars.Select(bar => bar.Close).ToArray();
        var t = c.Length - 1;
        var currentAtr = t >= 0 ? atr[t] : null;
        var sigma = Sigma(c, t, 20);
        void Put(string name, double? raw, double? denominator, string reason = "InsufficientHistory")
        {
            double? score = null;
            if (raw.HasValue && denominator.HasValue)
            {
                score = denominator > 0 ? Clip(raw.Value / denominator.Value) : raw == 0 ? 0 : null;
            }
            variables[name] = new(raw, score, "Directional", score.HasValue ? null : reason);
        }
        var sma50 = Average(c, t, 50);
        var sma500 = Average(c, t, 500);
        Put("Sma50Distance", t >= 0 ? c[t] - sma50 : null, p.Sma50DistanceScale * currentAtr);
        Put("Sma500Distance", t >= 0 ? c[t] - sma500 : null, p.Sma500DistanceScale * currentAtr);
        Put("Sma50Slope", sma50 - Average(c, t - 10, 50), p.Sma50SlopeScale * currentAtr);
        Put("Sma500Slope", sma500 - Average(c, t - 20, 500), p.Sma500SlopeScale * currentAtr);
        var rsi = Rsi(c);
        variables["Rsi14"] = new(rsi, rsi.HasValue ? Clip((rsi.Value - 50) / p.RsiScale) : null, "Directional",
            rsi.HasValue ? null : "InsufficientHistory");
        var macd = Macd(c);
        Put("MacdHistogram", macd, p.MacdAtrScale * currentAtr);
        Put("Roc20", t >= 20 ? c[t] / c[t - 20] - 1 : null, p.RocVolatilityScale * sigma * Math.Sqrt(20));
        Put("Roc60", t >= 60 ? c[t] / c[t - 60] - 1 : null, p.RocVolatilityScale * sigma * Math.Sqrt(60));
        variables["Atr14"] = new(currentAtr, currentAtr.HasValue ? 0 : null, "RiskContext", currentAtr.HasValue ? null : "UnqualifiedOrMissingOhlc");
        variables["HistoricalVolatility20"] = new(sigma * Math.Sqrt(p.SessionsPerYear), sigma.HasValue ? 0 : null, "RiskContext",
            sigma.HasValue ? null : "InsufficientHistory");
        var width = Width(c, t);
        variables["BollingerWidth20"] = new(width, width.HasValue ? 0 : null, "RiskContext", width.HasValue ? null : "InsufficientHistory");
        var volumeReady = t >= 40 && bars.Skip(t - 40).All(bar => bar.VolumeQualified && bar.Volume.HasValue && bar.Volume >= 0)
            && bars.Skip(t - 40).Take(20).Sum(bar => bar.Volume ?? 0) > 0
            && bars.Skip(t - 20).Take(20).Sum(bar => bar.Volume ?? 0) > 0
            && bars.Skip(t - 19).Take(20).Sum(bar => bar.Volume ?? 0) > 0;
        if (!volumeReady)
        {
            foreach (var name in new[] { "AverageVolume20", "RelativeVolume", "Obv20", "VolumeTrend" })
            {
                variables[name] = new(null, null, name is "Obv20" or "VolumeTrend" ? "Directional" : "ParticipationContext",
                    "UnqualifiedOrMissingVolume");
            }
            return variables;
        }
        var meanVolume = bars.Skip(t - 20).Take(20).Average(bar => bar.Volume!.Value);
        var oldMean = bars.Skip(t - 40).Take(20).Average(bar => bar.Volume!.Value);
        var relative = bars[t].Volume!.Value / meanVolume;
        var total = bars.Skip(t - 19).Take(20).Sum(bar => bar.Volume!.Value);
        var obvChange = Enumerable.Range(t - 19, 20).Sum(i => Math.Sign(c[i] - c[i - 1]) * bars[i].Volume!.Value);
        variables["AverageVolume20"] = new(meanVolume, 0, "ParticipationContext", ContextScore: Clip(relative - 1));
        variables["RelativeVolume"] = new(relative, 0, "ParticipationContext", ContextScore: Clip(relative - 1));
        Put("Obv20", obvChange, total);
        Put("VolumeTrend", Math.Sign(c[t] / c[t - 20] - 1) * (meanVolume / oldMean - 1), p.VolumeTrendScale);
        return variables;
    }

    private static void AddStructure(Dictionary<string, StaticTechnicalVariable> variables, List<StaticTechnicalPivot> pivots,
        StaticTechnicalBar[] bars, double?[] atr, StaticTechnicalParameters p)
    {
        foreach (var (kind, name) in new[] { ("High", "HigherHigh"), ("Low", "HigherLow") })
        {
            var candidates = pivots.Where(pivot => pivot.Kind == kind).TakeLast(2).ToArray();
            double? raw = null;
            double? score = null;
            if (candidates.Length == 2 && bars.Length > 0)
            {
                var latestIndex = Array.FindIndex(bars, bar => bar.Session == candidates[^1].Session);
                if (bars.Length - 1 - latestIndex <= p.PivotMaximumAgeSessions && atr[^1] > 0)
                {
                    raw = candidates[1].Price - candidates[0].Price;
                    score = Clip(raw.Value / (p.PivotAtrScale * atr[^1]!.Value));
                }
            }
            variables[name] = new(raw, score, "Directional", score.HasValue ? null : "InsufficientOrStaleConfirmedPivots");
        }
    }

    private static List<StaticTechnicalPivot> Pivots(StaticTechnicalBar[] bars, int radius)
    {
        var result = new List<StaticTechnicalPivot>();
        for (var i = radius; i + radius < bars.Length; i++)
        {
            var neighbours = Enumerable.Range(i - radius, 2 * radius + 1).Where(j => j != i).ToArray();
            if (bars[i].High.HasValue && neighbours.All(j => bars[j].High.HasValue && bars[i].High > bars[j].High))
            {
                result.Add(new("High", bars[i].Session, bars.Skip(i - radius).Take(2 * radius + 1).Max(bar => bar.AvailableAt), bars[i].High!.Value));
            }
            if (bars[i].Low.HasValue && neighbours.All(j => bars[j].Low.HasValue && bars[i].Low < bars[j].Low))
            {
                result.Add(new("Low", bars[i].Session, bars.Skip(i - radius).Take(2 * radius + 1).Max(bar => bar.AvailableAt), bars[i].Low!.Value));
            }
        }
        return result;
    }

    private static double? Risk(StaticTechnicalBar[] bars, double?[] atr, StaticTechnicalParameters p,
        IReadOnlyDictionary<string, double> weights, Dictionary<string, StaticTechnicalVariable> variables)
    {
        var t = bars.Length - 1;
        if (t < p.RiskHistorySessions + 20 || !atr[t].HasValue)
        {
            return null;
        }
        var c = bars.Select(bar => bar.Close).ToArray();
        var current = new[] { atr[t] / c[t], Sigma(c, t, 20), Width(c, t) };
        var ranks = new double[3];
        for (var k = 0; k < 3; k++)
        {
            if (!current[k].HasValue)
            {
                return null;
            }
            var count = 0.0;
            for (var i = t - p.RiskHistorySessions; i < t; i++)
            {
                var prior = k == 0 ? atr[i] / c[i] : k == 1 ? Sigma(c, i, 20) : Width(c, i);
                if (!prior.HasValue)
                {
                    return null;
                }
                count += prior < current[k] ? 1 : prior == current[k] ? 0.5 : 0;
            }
            ranks[k] = count / p.RiskHistorySessions;
            var name = k == 0 ? "Atr14" : k == 1 ? "HistoricalVolatility20" : "BollingerWidth20";
            variables[name] = variables[name] with
            {
                ContextScore = 2 * ranks[k] - 1
            };
        }
        return weights["Atr14"] * ranks[0] + weights["HistoricalVolatility20"] * ranks[1] + weights["BollingerWidth20"] * ranks[2];
    }

    private static string Regime(double[] c, double?[] atr, StaticTechnicalParameters p)
    {
        var state = "Transition";
        var candidate = state;
        var consecutive = 0;
        for (var t = 519; t < c.Length; t++)
        {
            var scale = atr[t];
            var direction = scale > 0 ? Clip((Average(c, t, 50)!.Value - Average(c, t, 500)!.Value) / (p.RegimeAtrScale * scale.Value)) : 0;
            var slope = scale > 0 ? Clip((Average(c, t, 50)!.Value - Average(c, t - 10, 50)!.Value) / (p.Sma50SlopeScale * scale.Value)) : 0;
            var next = direction >= p.RegimeDirectionalThreshold && slope > 0 ? "Bull"
                : direction <= -p.RegimeDirectionalThreshold && slope < 0 ? "Bear"
                : Math.Abs(direction) < p.RegimeSidewaysThreshold && Math.Abs(slope) < p.RegimeSidewaysThreshold ? "Sideways" : "Transition";
            consecutive = next == candidate ? consecutive + 1 : 1;
            candidate = next;
            if (consecutive >= p.RegimeConfirmationSessions)
            {
                state = candidate;
            }
        }
        return state;
    }

    private static bool Crash(double[] c, StaticTechnicalParameters p)
    {
        var t = c.Length - 1;
        var priorSigma = Sigma(c, t - 5, 20);
        return t >= 59 && priorSigma.HasValue
            && c[t] / c[t - 5] - 1 <= -Math.Max(p.CrashReturnThreshold, p.CrashVolatilityMultiplier * priorSigma.Value * Math.Sqrt(5))
            && c[t] / c.Skip(t - 59).Take(60).Max() - 1 <= -p.CrashDrawdownThreshold;
    }

    private static void ValidateBars(StaticTechnicalBar[] bars)
    {
        if (bars.Select(bar => bar.Session).Distinct().Count() != bars.Length
            || bars.Where((bar, i) => i > 0 && bar.Session <= bars[i - 1].Session).Any()
            || bars.Any(bar => bar.AvailableAt < bar.Session || !double.IsFinite(bar.Close) || bar.Close <= 0
                || bar.PriceConvention is not ("SplitAdjustedOhlcAsOfDecision-v1" or "CloseOnlyQualified-v1") || string.IsNullOrWhiteSpace(bar.Feed)
                || bar.SourceSha256.Length != 64 || !bar.SourceSha256.All(Uri.IsHexDigit)
                || bar.High.HasValue != bar.Low.HasValue
                || bar.High.HasValue && (!double.IsFinite(bar.High.Value) || !double.IsFinite(bar.Low!.Value)
                    || bar.Low <= 0 || bar.Low > bar.Close || bar.High < bar.Close)
                || bar.Volume.HasValue && (!double.IsFinite(bar.Volume.Value) || bar.Volume < 0))
            || bars.Select(bar => bar.PriceConvention).Distinct().Count() > 1
            || bars.Select(bar => bar.Feed).Distinct().Count() > 1)
        {
            throw new ArgumentException("Ordered homogeneous qualified price conventions and valid OHLC/provenance are required.");
        }
    }

    private static double?[] Atr(StaticTechnicalBar[] bars)
    {
        var output = new double?[bars.Length];
        if (bars.Length < 15 || bars.Any(bar => !bar.OhlcQualified || !bar.High.HasValue || !bar.Low.HasValue
            || bar.PriceConvention != "SplitAdjustedOhlcAsOfDecision-v1"))
        {
            return output;
        }
        var sum = 0.0;
        for (var i = 1; i < bars.Length; i++)
        {
            var tr = Math.Max(bars[i].High!.Value - bars[i].Low!.Value,
                Math.Max(Math.Abs(bars[i].High!.Value - bars[i - 1].Close), Math.Abs(bars[i].Low!.Value - bars[i - 1].Close)));
            if (i <= 14)
            {
                sum += tr;
                if (i == 14)
                {
                    output[i] = sum / 14;
                }
            }
            else
            {
                output[i] = (13 * output[i - 1]!.Value + tr) / 14;
            }
        }
        return output;
    }

    private static double? Rsi(double[] c)
    {
        if (c.Length < 15)
        {
            return null;
        }
        var gains = 0.0;
        var losses = 0.0;
        for (var i = 1; i < c.Length; i++)
        {
            var delta = c[i] - c[i - 1];
            gains = i <= 14 ? gains + Math.Max(delta, 0) / 14 : (13 * gains + Math.Max(delta, 0)) / 14;
            losses = i <= 14 ? losses + Math.Max(-delta, 0) / 14 : (13 * losses + Math.Max(-delta, 0)) / 14;
        }
        return gains + losses == 0 ? 50 : 100 * gains / (gains + losses);
    }

    private static double? Macd(double[] c)
    {
        var fast = Ema(c.Select(value => (double?)value).ToArray(), 12);
        var slow = Ema(c.Select(value => (double?)value).ToArray(), 26);
        var macd = fast.Zip(slow, (left, right) => left - right).ToArray();
        var signal = Ema(macd, 9);
        return c.Length == 0 ? null : macd[^1] - signal[^1];
    }

    private static double?[] Ema(double?[] values, int n)
    {
        var result = new double?[values.Length];
        var first = Array.FindIndex(values, value => value.HasValue);
        if (first < 0 || first + n > values.Length)
        {
            return result;
        }
        var seed = first + n - 1;
        result[seed] = values.Skip(first).Take(n).Average();
        for (var i = seed + 1; i < values.Length; i++)
        {
            result[i] = values[i] * (2.0 / (n + 1)) + result[i - 1] * (1 - 2.0 / (n + 1));
        }
        return result;
    }

    private static double? Average(double[] values, int t, int n) => t < n - 1 ? null : values.Skip(t - n + 1).Take(n).Average();

    private static double? Sigma(double[] c, int t, int n)
    {
        if (t < n)
        {
            return null;
        }
        var returns = Enumerable.Range(t - n + 1, n).Select(i => Math.Log(c[i] / c[i - 1])).ToArray();
        var mean = returns.Average();
        return Math.Sqrt(returns.Sum(value => Math.Pow(value - mean, 2)) / (n - 1));
    }

    private static double? Width(double[] c, int t)
    {
        var mean = Average(c, t, 20);
        return mean.HasValue ? 4 * Math.Sqrt(c.Skip(t - 19).Take(20).Average(value => Math.Pow(value - mean.Value, 2))) / mean.Value : null;
    }

    private static double Clip(double value) => Math.Clamp(value, -1, 1);
}
