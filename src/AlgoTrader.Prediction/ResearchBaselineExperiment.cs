using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

public static class ResearchBaselineExperiment
{
    public static ResearchBaselineReport Run(ResearchBaselineSeries[] series, ResearchBaselineFold[] folds,
        ResearchBaselineProtocol protocol, DateTimeOffset evaluationCutoff)
    {
        ResearchBaselineIntegrity.Validate(protocol);
        if (series is null || series.Length is < 1 or > 20 || series.Any(row => row is null)
            || series.Select(row => row.Symbol).Distinct(StringComparer.Ordinal).Count() != series.Length
            || series.Select(row => row.InstrumentId).Distinct(StringComparer.Ordinal).Count() != series.Length
            || folds is null || folds.Length is < 1 or > 100 || folds.Any(fold => fold is null
                || string.IsNullOrWhiteSpace(fold.Id) || fold.TestStart >= fold.TestEnd)
            || folds.Select(fold => fold.Id).Distinct(StringComparer.Ordinal).Count() != folds.Length)
        {
            throw new ArgumentException("Unique bounded research assets and explicit folds are required.");
        }
        var ordered = folds.OrderBy(fold => fold.TestStart).ToArray();
        if (ordered.Zip(ordered.Skip(1)).Any(pair => pair.First.TestEnd > pair.Second.TestStart))
        {
            throw new ArgumentException("Research test windows cannot overlap.");
        }
        var inputs = series.OrderBy(row => row.Symbol, StringComparer.Ordinal).ToArray();
        var datasets = inputs.Select(row => ResearchBaselineDatasetBuilder.Build(row, protocol)).ToArray();
        var models = new List<ResearchBaselineModel>();
        var predictions = new List<ResearchBaselinePrediction>();
        var skipped = new List<string>();
        foreach (var fold in ordered)
        {
            var training = new List<(string Symbol, TrainingFeatureObservation Feature, TrainingOutcomeLabel Label)>();
            var testing = new List<(string Symbol, TrainingFeatureObservation Feature, TrainingOutcomeLabel Label)>();
            for (var index = 0; index < datasets.Length; index++)
            {
                var dataset = datasets[index];
                var before = inputs[index].Points.Where(point => point.DecisionAtUtc < fold.TestStart).ToArray();
                if (before.Length <= protocol.EmbargoSessions || dataset.Observations[0].AsOf >= fold.TestStart
                    || !dataset.Observations.Any(row => row.AsOf >= fold.TestStart && row.AsOf < fold.TestEnd))
                {
                    continue;
                }
                var embargo = protocol.EmbargoSessions == 0 ? TimeSpan.Zero
                    : fold.TestStart - before[^protocol.EmbargoSessions].DecisionAtUtc;
                PurgedResearchFold selected;
                try
                {
                    selected = ResearchWalkForward.Select(dataset, dataset.Observations[0].AsOf,
                        fold.TestStart, fold.TestEnd, embargo);
                }
                catch (ArgumentException)
                {
                    // Invalid dataset/protocol was checked above; an empty eligible fold is reported explicitly.
                    continue;
                }
                var labels = dataset.Labels.ToDictionary(row => (row.EventId, row.AsOf));
                var features = dataset.Observations.ToDictionary(row => (row.EventId, row.AsOf));
                foreach (var key in selected.Training)
                {
                    training.Add((inputs[index].Symbol, features[(key.EventId, key.AsOf)], labels[(key.EventId, key.AsOf)]));
                }
                foreach (var key in selected.Test)
                {
                    if (labels.TryGetValue((key.EventId, key.AsOf), out var label)
                        && label.OutcomeKnownAt <= evaluationCutoff && label.AvailableAt <= evaluationCutoff)
                    {
                        testing.Add((inputs[index].Symbol, features[(key.EventId, key.AsOf)], label));
                    }
                }
            }
            var train = training.OrderBy(row => row.Feature.AsOf).ThenBy(row => row.Symbol, StringComparer.Ordinal).ToArray();
            var positives = train.Count(row => row.Label.Occurred);
            if (train.Length < protocol.MinimumTrainingRows || positives < protocol.MinimumClassRows
                || train.Length - positives < protocol.MinimumClassRows || testing.Count == 0)
            {
                skipped.Add(fold.Id + ": insufficient eligible training classes or mature test labels");
                continue;
            }
            var classifier = LogisticModelFitter.Fit(train.Select(row => row.Feature.Values).ToArray(),
                train.Select(row => row.Label.Occurred).ToArray(), protocol.Epochs, protocol.LearningRate, protocol.L2);
            var global = (double)positives / train.Length;
            var perAsset = train.GroupBy(row => row.Symbol).ToDictionary(group => group.Key,
                group => group.Count() >= 50 ? group.Average(row => row.Label.Occurred ? 1.0 : 0.0) : global,
                StringComparer.Ordinal);
            var trainingHash = ResearchBaselineIntegrity.Hash(train.Select(row => new { row.Symbol, row.Feature, row.Label }));
            var modelId = ResearchBaselineIntegrity.Hash(new
            {
                protocol,
                fold,
                trainingHash,
                classifier.Means,
                classifier.Scales,
                classifier.Weights
            });
            models.Add(new(modelId, fold.Id, fold.TestStart.AddTicks(-1), trainingHash, classifier.Means,
                classifier.Scales, classifier.Weights, train.Length, positives, global, perAsset));
            foreach (var row in testing.OrderBy(row => row.Feature.AsOf).ThenBy(row => row.Symbol, StringComparer.Ordinal))
            {
                predictions.Add(new(row.Symbol, row.Feature.AsOf, modelId, classifier.Predict(row.Feature.Values),
                    global, perAsset.GetValueOrDefault(row.Symbol, global), row.Label.Occurred));
            }
        }
        if (predictions.Count == 0)
        {
            throw new InvalidOperationException("No evaluable fold; research success cannot be inferred.");
        }
        var rows = predictions.ToArray();
        var identity = ResearchBaselineIntegrity.Hash(new
        {
            protocol,
            ordered,
            evaluationCutoff,
            Datasets = datasets.Select(row => row.Id).ToArray(),
            Models = models,
            Predictions = rows
        });
        return new(identity, protocol, "HistoricalReconstruction", datasets.Select(row => row.Id).ToArray(),
            models.ToArray(), rows, ResearchBaselineEvaluation.Evaluate(rows),
            rows.GroupBy(row => row.Symbol).ToDictionary(group => group.Key, group => ResearchBaselineEvaluation.Evaluate(group.ToArray())),
            rows.GroupBy(row => row.AsOf.Year.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .ToDictionary(group => group.Key, group => ResearchBaselineEvaluation.Evaluate(group.ToArray())),
            skipped.ToArray(), "ResearchControlsExecuted")
        {
            UncertaintyAgainstGlobalBaseline = new[] { 20, 60 }
                .Where(block => rows.Select(row => DateOnly.FromDateTime(row.AsOf.UtcDateTime)).Distinct().Count() >= block)
                .Select(block => ResearchBaselineBootstrap.Estimate(rows, block)).ToArray()
        };
    }
}
