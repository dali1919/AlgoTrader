using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public static class StaticForwardCampaign
{
    private static readonly string[] Features = ["AssetFrequency", "StateScore", "StateScoreAndRegime", "Momentum", "MomentumChange"];

    public static async Task<int> RunAsync(string requestPath, string outputDirectory, CancellationToken cancellationToken = default)
    {
        if (Directory.Exists(outputDirectory) || File.Exists(outputDirectory))
        {
            throw new InvalidOperationException("A fresh campaign output directory is required.");
        }
        var bytes = await File.ReadAllBytesAsync(requestPath, cancellationToken);
        var json = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var request = JsonSerializer.Deserialize<StaticForwardCampaignRequest>(bytes, json)
            ?? throw new ArgumentException("A complete chronological campaign request is required.");
        Validate(request);
        Directory.CreateDirectory(outputDirectory);
        // Freeze the source-bound request and candidate set before fitting or inspecting evaluation outcomes.
        await File.WriteAllBytesAsync(Path.Combine(outputDirectory, "request.json"), bytes, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "plan.json"), JsonSerializer.Serialize(new
        {
            RequestSha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            request.SourceFingerprint,
            request.Options,
            request.InnerTrainingFraction,
            request.InnerEmbargoSessions,
            Features,
            TieBreak = "Declared candidate order; AssetFrequency first",
            EvaluationType = "RetrospectiveDevelopment",
            PredictiveValidation = "NotEstablished"
        }), cancellationToken);
        var lookup = request.Observations.ToDictionary(row => (row.AssetId, row.AsOf));
        var trials = new List<object>();
        var selections = new List<object>();
        using var writer = new StreamWriter(Path.Combine(outputDirectory, "predictions.jsonl"));
        using var latest = new StreamWriter(Path.Combine(outputDirectory, "latest.jsonl"));
        foreach (var fold in request.Folds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RunFold(request, fold, lookup, outputDirectory, fold.IsLatest ? latest : writer, trials, selections);
        }
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "trials.json"), JsonSerializer.Serialize(trials), cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "selection.json"), JsonSerializer.Serialize(selections), cancellationToken);
        return 0;
    }

    private static void RunFold(StaticForwardCampaignRequest request, StaticForwardCampaignFold fold,
        Dictionary<(string AssetId, DateTimeOffset AsOf), StaticForwardObservation> lookup, string output,
        StreamWriter writer, List<object> allTrials, List<object> selections)
    {
        var train = request.Observations.Where(row => row.Outcome.HasValue
            && fold.KnowledgeLimits.TryGetValue(row.AssetId, out var limit)
            && row.AsOf < limit && row.OutcomeKnownAt < limit).ToArray();
        var dates = train.Select(row => row.AsOf).Distinct().Order().ToArray();
        var split = (int)(dates.Length * request.InnerTrainingFraction);
        if (split < 1 || split >= dates.Length)
        {
            throw new ArgumentException("The fold needs distinct past training and validation dates.");
        }
        var validationStart = dates[split];
        var innerLimits = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        foreach (var asset in fold.KnowledgeLimits.Keys)
        {
            var priorSessions = request.Sessions[asset].Where(time => time < validationStart).ToArray();
            if (priorSessions.Length < request.InnerEmbargoSessions)
            {
                throw new ArgumentException("Insufficient source sessions for the declared inner embargo.");
            }
            innerLimits[asset] = priorSessions[^request.InnerEmbargoSessions];
        }
        var inner = train.Where(row => row.AsOf < innerLimits[row.AssetId] && row.OutcomeKnownAt < innerLimits[row.AssetId]).ToArray();
        var validation = train.Where(row => row.AsOf >= validationStart).ToArray();
        var scores = new Dictionary<string, (double Brier, double LogLoss, double Coverage)>();
        foreach (var feature in Features)
        {
            var model = StaticForwardTableFitter.Fit(inner, innerLimits, validationStart.AddTicks(-1),
                request.Options with
                {
                    Feature = feature
                });
            var predictions = validation.Select(row => StaticForwardProjector.Project(model, ProjectionRequest(row, request.Options.ProtocolFingerprint))).ToArray();
            scores[feature] = (predictions.Select((prediction, i) => Brier(prediction.Probabilities, validation[i].Outcome!.Value)).Average(),
                predictions.Select((prediction, i) => -Math.Log(Math.Max(1e-15, prediction.Probabilities[validation[i].Outcome!.Value]))).Average(),
                predictions.Count(prediction => prediction.ProjectedClass.HasValue) / (double)predictions.Length);
        }
        var selected = Features.OrderBy(feature => scores[feature].Brier).ThenBy(feature => Array.IndexOf(Features, feature)).First();
        if (scores[selected].Brier >= scores["AssetFrequency"].Brier)
        {
            selected = "AssetFrequency";
        }
        var fitted = new Dictionary<string, StaticForwardModel>();
        foreach (var feature in Features)
        {
            var trial = scores[feature];
            var selectionStatus = selected != feature ? "PredeclaredAblationNotSelected"
                : feature == "AssetFrequency" ? "FrequencyFallbackNoValidationGain" : "SelectedByPastValidationBrier";
            var evidence = new StaticForwardValidationEvidence(validationStart, validation.Max(row => row.AsOf),
                validation.Max(row => row.OutcomeKnownAt!.Value), validation.Length, trial.Brier, scores["AssetFrequency"].Brier,
                trial.LogLoss, trial.Coverage, selectionStatus);
            var model = StaticForwardTableFitter.Fit(train, fold.KnowledgeLimits, fold.TrainingAsOf,
                request.Options with
                {
                    Feature = feature
                }, evidence);
            var path = Path.Combine(output, fold.Id + "." + feature + ".model.json");
            File.WriteAllText(path, JsonSerializer.Serialize(model));
            fitted[feature] = JsonSerializer.Deserialize<StaticForwardModel>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Model reload failed.");
            allTrials.Add(new
            {
                Fold = fold.Id,
                Feature = feature,
                InnerRows = inner.Length,
                ValidationRows = validation.Length,
                ValidationStart = validationStart,
                InnerKnowledgeThrough = inner.Max(row => row.OutcomeKnownAt),
                trial.Brier,
                trial.LogLoss,
                trial.Coverage,
                Selected = selected == feature
            });
        }
        selections.Add(new
        {
            Fold = fold.Id,
            SelectedFeature = selected,
            fold.TrainingAsOf,
            fold.KnowledgeLimits,
            TrainingRows = train.Length,
            TrainingKnowledgeThrough = train.Max(row => row.OutcomeKnownAt),
            ValidationStart = validationStart,
            ValidationRows = validation.Length,
            SelectedValidationBrier = scores[selected].Brier,
            FrequencyValidationBrier = scores["AssetFrequency"].Brier
        });
        foreach (var key in fold.EvaluationKeys)
        {
            var row = lookup[(key.AssetId, key.AsOf)];
            var projections = Features.ToDictionary(feature => feature,
                feature => StaticForwardProjector.Project(fitted[feature], ProjectionRequest(row, request.Options.ProtocolFingerprint)));
            writer.WriteLine(JsonSerializer.Serialize(new
            {
                Symbol = row.AssetId,
                row.AsOf,
                row.Outcome,
                row.OutcomeKnownAt,
                row.LogHalfWidth,
                row.ForwardLogReturn,
                SelectedFeature = selected,
                Projection = projections[selected],
                Ablations = projections.ToDictionary(pair => pair.Key, pair => new
                {
                    pair.Value.Probabilities,
                    pair.Value.MostLikelyClass,
                    pair.Value.ExpectedClass,
                    pair.Value.ProjectedClass,
                    pair.Value.ExpectedLogReturn,
                    pair.Value.UsedFeature
                })
            }));
        }
        writer.Flush();
        Console.WriteLine($"StaticForwardCampaign: {fold.Id}; train={train.Length}; validation={validation.Length}; selected={selected}; rows={fold.EvaluationKeys.Length}");
    }

    private static void Validate(StaticForwardCampaignRequest request)
    {
        if (request.Observations is null || request.Sessions is null || request.Folds is null || request.Options is null
            || request.Folds.Length == 0 || request.SourceFingerprint is null || request.SourceFingerprint.Length != 64
            || !request.SourceFingerprint.All(Uri.IsHexDigit) || !double.IsFinite(request.InnerTrainingFraction)
            || request.InnerTrainingFraction <= 0 || request.InnerTrainingFraction >= 1
            || request.Options.HorizonSessions < 1 || request.InnerEmbargoSessions < request.Options.HorizonSessions
            || request.Sessions.Any(pair => pair.Value is null || pair.Value.Length == 0
                || !pair.Value.SequenceEqual(pair.Value.Distinct().Order()))
            || request.Observations.Select(row => (row.AssetId, row.AsOf)).Distinct().Count() != request.Observations.Length
            || request.Folds.Select(fold => fold.Id).Distinct().Count() != request.Folds.Length
            || request.Folds.Count(fold => fold.IsLatest) > 1)
        {
            throw new ArgumentException("A source-bound dataset, ordered sessions and unique chronological folds are required.");
        }
        var sessionSets = request.Sessions.ToDictionary(pair => pair.Key, pair => pair.Value.ToHashSet());
        if (request.Observations.Any(row => !sessionSets.TryGetValue(row.AssetId, out var sessions) || !sessions.Contains(row.AsOf)))
        {
            throw new ArgumentException("Every feature observation must belong to its declared source session calendar.");
        }
        var sessionIndices = request.Sessions.ToDictionary(pair => pair.Key,
            pair => pair.Value.Select((time, index) => (time, index)).ToDictionary(item => item.time, item => item.index));
        foreach (var row in request.Observations)
        {
            var hasOutcome = row.Outcome.HasValue;
            var horizonIndex = (long)sessionIndices[row.AssetId][row.AsOf] + request.Options.HorizonSessions;
            if (hasOutcome != row.OutcomeKnownAt.HasValue || hasOutcome != row.ForwardLogReturn.HasValue
                || hasOutcome && (horizonIndex >= request.Sessions[row.AssetId].Length || horizonIndex < 0
                    || row.OutcomeKnownAt != request.Sessions[row.AssetId][(int)horizonIndex]))
            {
                throw new ArgumentException("Mature outcome availability must match the declared target horizon in source sessions; unknown tails must remain entirely null.");
            }
        }
        var lookup = request.Observations.ToDictionary(row => (row.AssetId, row.AsOf));
        var evaluationKeys = new HashSet<(string, DateTimeOffset)>();
        foreach (var fold in request.Folds)
        {
            if (string.IsNullOrWhiteSpace(fold.Id) || fold.Id.Any(value => !char.IsAsciiLetterOrDigit(value) && value is not ('-' or '_'))
                || fold.KnowledgeLimits is null || fold.KnowledgeLimits.Count == 0 || fold.EvaluationKeys is null || fold.EvaluationKeys.Length == 0
                || fold.KnowledgeLimits.Any(pair => !request.Sessions.ContainsKey(pair.Key) || pair.Value >= fold.TrainingAsOf
                    || !sessionSets[pair.Key].Contains(pair.Value)))
            {
                throw new ArgumentException("Fold identities, exact past knowledge limits and evaluation keys are required.");
            }
            foreach (var key in fold.EvaluationKeys)
            {
                if (!evaluationKeys.Add((key.AssetId, key.AsOf)) || !lookup.TryGetValue((key.AssetId, key.AsOf), out var row)
                    || !fold.KnowledgeLimits.ContainsKey(key.AssetId) || key.AsOf <= fold.TrainingAsOf
                    || fold.IsLatest == row.Outcome.HasValue)
                {
                    throw new ArgumentException("Evaluation keys must be unique, source-backed and strictly after training, with explicit latest missing outcomes.");
                }
            }
        }
    }

    private static StaticForwardRequest ProjectionRequest(StaticForwardObservation row, string fingerprint) =>
        new(row.AssetId, row.AsOf, row.StateScore, row.MomentumScore, row.Regime, row.LogHalfWidth,
            row.CoreFactorsAvailable, row.MomentumChangeScore, fingerprint);

    private static double Brier(IReadOnlyList<double> probabilities, int outcome) =>
        Enumerable.Range(0, 3).Sum(index => Math.Pow(probabilities[index] - (index == outcome ? 1 : 0), 2));
}
