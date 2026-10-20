using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

public static class DirectionalResearchExperiment
{
    public static DirectionalResearchReport Run(ResearchBaselineSeries[] series, ResearchBaselineFold[] folds,
        DirectionalResearchProtocol protocol, DateTimeOffset evaluationCutoff)
    {
        DirectionalResearchIntegrity.Validate(protocol);
        if (series is null || series.Length is < 1 or > 20 || series.Any(row => row is null)
            || series.Select(row => row.Symbol).Distinct(StringComparer.Ordinal).Count() != series.Length
            || series.Select(row => row.InstrumentId).Distinct(StringComparer.Ordinal).Count() != series.Length
            || folds is null || folds.Length is < 1 or > 100
            || folds.Any(fold => fold is null || string.IsNullOrWhiteSpace(fold.Id) || fold.TestStart >= fold.TestEnd)
            || folds.Select(fold => fold.Id).Distinct(StringComparer.Ordinal).Count() != folds.Length)
        {
            throw new ArgumentException("Unique bounded directional assets and explicit folds are required.");
        }
        var ordered = folds.OrderBy(fold => fold.TestStart).ToArray();
        if (ordered.Zip(ordered.Skip(1)).Any(pair => pair.First.TestEnd > pair.Second.TestStart))
        {
            throw new ArgumentException("Directional evaluation folds cannot overlap.");
        }
        var inputs = series.OrderBy(row => row.Symbol, StringComparer.Ordinal).ToArray();
        var datasets = inputs.Select(row => DirectionalResearchDataset.Build(row, protocol)).ToArray();
        var ids = datasets.Select((rows, i) => ResearchBaselineIntegrity.Hash(new
        {
            inputs[i].SourceSha256,
            inputs[i].InstrumentId,
            inputs[i].CalendarId,
            inputs[i].CatalogVersionId,
            protocol,
            Rows = rows
        })).ToArray();
        var models = new List<DirectionalResearchModel>();
        var predictions = new List<DirectionalResearchPrediction>();
        var skipped = new List<string>();
        foreach (var fold in ordered)
        {
            var test = datasets.SelectMany(rows => rows).Where(row => row.AsOf >= fold.TestStart && row.AsOf < fold.TestEnd
                && row.Outcome is not null && row.OutcomeKnownAt <= evaluationCutoff).ToArray();
            var model = test.Length == 0 ? null : Fit(inputs, datasets, protocol, fold.TestStart, fold.Id);
            if (model is null)
            {
                skipped.Add(fold.Id + ": insufficient eligible training classes or mature test labels");
                continue;
            }
            models.Add(model);
            predictions.AddRange(test.OrderBy(row => row.AsOf).ThenBy(row => row.Symbol, StringComparer.Ordinal)
                .Select(row => Predict(row, model)));
        }
        if (predictions.Count == 0)
        {
            throw new InvalidOperationException("No evaluable directional fold.");
        }
        var latestModel = Fit(inputs, datasets, protocol, evaluationCutoff.AddTicks(1), "latest")
            ?? throw new InvalidOperationException("Insufficient eligible directional training for the latest forecast.");
        var latest = datasets.Select(rows => rows.Last(row => row.AsOf <= evaluationCutoff))
            .Select(row => Predict(row with { Outcome = null, OutcomeKnownAt = null, ForwardLogReturn = null }, latestModel)).ToArray();
        var all = predictions.ToArray();
        var identity = ResearchBaselineIntegrity.Hash(new
        {
            protocol,
            ordered,
            evaluationCutoff,
            ids,
            models,
            all,
            latestModel,
            latest
        });
        return new(identity, protocol, ids, models.ToArray(), all, Evaluate(all),
            all.GroupBy(row => row.Symbol).ToDictionary(group => group.Key, group => Evaluate(group.ToArray())),
            all.GroupBy(row => row.AsOf.Year.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .ToDictionary(group => group.Key, group => Evaluate(group.ToArray())),
            skipped.ToArray(), latestModel, latest);
    }

    public static DirectionalResearchMetrics Evaluate(DirectionalResearchPrediction[] rows)
    {
        if (rows.Length == 0 || rows.Any(row => row.Outcome is null || (int)row.Outcome is < 0 or > 2
            || new[] { row.Probabilities, row.GlobalBaseline, row.AssetBaseline }.Any(probabilities => probabilities.Length != 3
                || probabilities.Any(value => !double.IsFinite(value) || value is < 0 or > 1)
                || Math.Abs(probabilities.Sum() - 1) > 1e-10)))
        {
            throw new ArgumentException("Mature directional outcomes and finite normalized three-class probabilities are required.");
        }
        var confusion = Enumerable.Range(0, 3).Select(_ => new int[3]).ToArray();
        foreach (var row in rows)
        {
            var chosen = Array.IndexOf(row.Probabilities, row.Probabilities.Max());
            confusion[(int)row.Outcome!.Value][chosen]++;
        }
        var bins = new List<DirectionalCalibrationBin>();
        for (var k = 0; k < 3; k++)
        {
            for (var bin = 0; bin < 10; bin++)
            {
                var selected = rows.Where(row => Math.Min(9, (int)(row.Probabilities[k] * 10)) == bin).ToArray();
                bins.Add(new(k, bin, selected.Length, selected.Length == 0 ? null : selected.Average(row => row.Probabilities[k]),
                    selected.Length == 0 ? null : selected.Average(row => (int)row.Outcome!.Value == k ? 1.0 : 0.0)));
            }
        }
        double Brier(Func<DirectionalResearchPrediction, double[]> select) => rows.Average((DirectionalResearchPrediction row) =>
            Enumerable.Range(0, 3).Sum(k => Math.Pow(select(row)[k] - ((int)row.Outcome!.Value == k ? 1 : 0), 2)));
        return new(rows.Length, Brier(row => row.Probabilities), Brier(row => row.GlobalBaseline), Brier(row => row.AssetBaseline),
            rows.Average(row => -Math.Log(Math.Max(1e-15, row.Probabilities[(int)row.Outcome!.Value]))),
            (double)Enumerable.Range(0, 3).Sum(k => confusion[k][k]) / rows.Length,
            Enumerable.Range(0, 3).Select(k => rows.Count(row => (int)row.Outcome!.Value == k)).ToArray(), confusion, bins.ToArray());
    }

    private static DirectionalResearchModel? Fit(ResearchBaselineSeries[] inputs, DirectionalResearchRow[][] datasets,
        DirectionalResearchProtocol protocol, DateTimeOffset start, string foldId)
    {
        var limits = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var training = new List<DirectionalResearchRow>();
        for (var i = 0; i < inputs.Length; i++)
        {
            var before = inputs[i].Points.Where(point => point.DecisionAtUtc < start).ToArray();
            if (before.Length <= protocol.EmbargoSessions)
            {
                continue;
            }
            var limit = protocol.EmbargoSessions == 0 ? start : before[^protocol.EmbargoSessions].DecisionAtUtc;
            limits.Add(inputs[i].Symbol, limit);
            training.AddRange(datasets[i].Where(row => row.AsOf < limit && row.OutcomeKnownAt < limit && row.Outcome is not null));
        }
        var train = training.OrderBy(row => row.AsOf).ThenBy(row => row.Symbol, StringComparer.Ordinal).ToArray();
        var counts = Enumerable.Range(0, 3).Select(k => train.Count(row => (int)row.Outcome!.Value == k)).ToArray();
        if (train.Length < protocol.MinimumTrainingRows || counts.Any(count => count < protocol.MinimumClassRows))
        {
            return null;
        }
        var classifier = DirectionalClassifier.Fit(train.Select(row => row.Features).ToArray(),
            train.Select(row => row.Outcome!.Value).ToArray(), protocol);
        var global = counts.Select(count => (double)count / train.Length).ToArray();
        var assets = train.GroupBy(row => row.Symbol).ToDictionary(group => group.Key,
            group => group.Count() >= 50 ? Enumerable.Range(0, 3).Select(k => group.Average(row => (int)row.Outcome!.Value == k ? 1.0 : 0.0)).ToArray()
                : global, StringComparer.Ordinal);
        var trainingHash = ResearchBaselineIntegrity.Hash(new
        {
            Sources = inputs.Select(row => row.SourceSha256),
            Rows = train
        });
        var id = ResearchBaselineIntegrity.Hash(new
        {
            protocol,
            foldId,
            start,
            limits,
            trainingHash,
            classifier,
            global,
            assets
        });
        return new(id, foldId, start.AddTicks(-1), trainingHash, limits, train.Length, counts, classifier, global, assets);
    }

    private static DirectionalResearchPrediction Predict(DirectionalResearchRow row, DirectionalResearchModel model)
        => new(row.Symbol, row.AsOf, model.Id, row.ReferenceLevel, row.LowerLevel, row.UpperLevel, row.LogHalfWidth,
            model.Classifier.Predict(row.Features), model.GlobalBaseline,
            model.AssetBaselines.GetValueOrDefault(row.Symbol, model.GlobalBaseline), row.Outcome, row.OutcomeKnownAt);
}
