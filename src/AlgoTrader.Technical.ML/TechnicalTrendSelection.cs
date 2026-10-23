namespace AlgoTrader.Technical.ML;

internal static class TechnicalTrendSelection
{
    internal static TechnicalTrendSelectionDecision Select(TechnicalMlRow[] rows, float[][] scores,
        TechnicalTrendProtocol protocol, double[] frequencies, Dictionary<string, double[]> assetFrequencies)
    {
        var options = protocol.Selection ?? throw new ArgumentException("An explicit selection policy is required.");
        options.Validate();
        var dates = rows.Select(row => row.AsOf.UtcDateTime.Date).Distinct().Order().ToArray();
        var validationIndex = Math.Clamp((int)Math.Floor(dates.Length * (1 - options.ValidationFraction)), 0, dates.Length - 1);
        var validationStart = new DateTimeOffset(dates[validationIndex], TimeSpan.Zero);
        var fitting = Enumerable.Range(0, rows.Length).Where(index => rows[index].AsOf < validationStart
            && rows[index].LabelEndAt < validationStart).ToArray();
        var validation = Enumerable.Range(0, rows.Length).Where(index => rows[index].AsOf >= validationStart).ToArray();
        var validationDates = validation.Select(index => rows[index].AsOf.UtcDateTime.Date).Distinct().Count();
        int[] Support(int[] indices) => Enumerable.Range(0, protocol.ClassNames.Count)
            .Select(label => indices.Count(index => protocol.Classify(rows[index].ForwardReturn!.Value) == label)).ToArray();
        var fittingSupport = Support(fitting);
        var validationSupport = Support(validation);
        var decision = new TechnicalTrendSelectionDecision("Reference", "InsufficientPurgedSelectionSupport", 1,
            fitting.Length, validation.Length, validationDates, fittingSupport, validationSupport,
            fitting.Select(index => rows[index].LabelEndAt).Max(), validationStart,
            validation.Select(index => rows[index].LabelEndAt).Max(), []);
        var supported = protocol.Support is null
            ? fittingSupport.All(count => count >= protocol.MinimumClassSupport) && validationSupport.All(count => count >= protocol.MinimumClassSupport)
            : protocol.Support.Accepts(fitting.Select(index => rows[index]).ToArray(), protocol, "Fitting")
                && protocol.Support.Accepts(validation.Select(index => rows[index]).ToArray(), protocol, "Selection");
        if (validationDates < options.MinimumValidationDates || !supported)
        {
            return decision;
        }
        TechnicalTrendCandidateScore Evaluate(string mode, double inverseTemperature)
        {
            var loss = 0d;
            var brier = 0d;
            foreach (var index in validation)
            {
                var label = protocol.Classify(rows[index].ForwardReturn!.Value);
                var probabilities = mode == "Reference"
                    ? assetFrequencies.GetValueOrDefault(rows[index].Symbol) ?? frequencies
                    : TechnicalTrendCalibration.Apply(scores[index], inverseTemperature, protocol.CalibrationOptions.ProbabilityFloor);
                loss -= Math.Log(Math.Max(protocol.CalibrationOptions.ProbabilityFloor, probabilities[label]));
                brier += probabilities.Select((value, category) => Math.Pow(value - (category == label ? 1 : 0), 2)).Sum();
            }
            return new(mode, inverseTemperature, loss / validation.Length, brier / validation.Length);
        }
        var reference = Evaluate("Reference", 1);
        var candidates = new List<TechnicalTrendCandidateScore> { reference, Evaluate("Raw", 1) };
        if (protocol.CalibrationOptions.Enabled)
        {
            var inverseTemperature = TechnicalTrendCalibration.Fit(fitting.Select(index => scores[index]).ToArray(),
                fitting.Select(index => protocol.Classify(rows[index].ForwardReturn!.Value)).ToArray(), protocol.CalibrationOptions);
            candidates.Add(Evaluate("Calibrated", inverseTemperature));
        }
        var selected = candidates.Where(candidate => candidate.Mode != "Reference"
            && reference.LogLoss - candidate.LogLoss > options.MinimumLogLossImprovement
            && reference.BrierScore - candidate.BrierScore > options.MinimumBrierImprovement)
            .OrderBy(candidate => candidate.LogLoss).ThenBy(candidate => candidate.BrierScore)
            .ThenBy(candidate => candidate.Mode != "Raw").FirstOrDefault();
        return decision with
        {
            Mode = selected?.Mode ?? "Reference",
            Reason = selected is null ? "NoCandidateImprovesBothProperScores" : "ImprovesBothProperScoresOnPreTestValidation",
            InverseTemperature = selected?.InverseTemperature ?? 1,
            Candidates = candidates.ToArray()
        };
    }
}

