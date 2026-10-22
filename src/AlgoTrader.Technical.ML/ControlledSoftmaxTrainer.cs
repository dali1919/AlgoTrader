namespace AlgoTrader.Technical.ML;

internal static class ControlledSoftmaxTrainer
{
    internal static ControlledSoftmaxModel Train(float[][] features, int[] labels, int classes,
        int seed, ControlledTrainingOptions options)
    {
        options.Validate();
        if (features is null || labels is null || features.Length == 0 || labels.Length != features.Length
            || classes < 2 || features[0] is null || features[0].Length == 0
            || features.Any(row => row is null || row.Length != features[0].Length || row.Any(value => !float.IsFinite(value)))
            || labels.Any(label => label < 0 || label >= classes) || labels.Distinct().Count() != classes)
        {
            throw new ArgumentException("Finite matching training rows with every declared class are required.");
        }
        var dimensions = features[0].Length;
        var mean = Enumerable.Range(0, dimensions).Select(j => features.Average(row => (double)row[j])).ToArray();
        var scale = Enumerable.Range(0, dimensions).Select(j => Math.Max(1e-8,
            Math.Sqrt(features.Average(row => Math.Pow(row[j] - mean[j], 2))))).ToArray();
        var input = features.Select(row => row.Select((value, j) =>
            Math.Clamp((value - mean[j]) / scale[j], -options.FeatureClip, options.FeatureClip)).Append(1).ToArray()).ToArray();
        var random = new Random(seed);
        var weights = Enumerable.Range(0, classes).Select(_ => Enumerable.Range(0, dimensions + 1)
            .Select(_ => (random.NextDouble() - .5) * .01).ToArray()).ToArray();
        var controller = new StabilityPiController(options);
        var trace = new List<ControlledTrainingTrace>();
        var penalty = options.Mode == "Fixed" ? options.FixedPenalty : options.InitialPenalty;
        for (var block = 0; block < options.Blocks; block++)
        {
            var warmup = block < options.WarmupBlocks;
            var effectivePenalty = options.Mode == "Baseline" || warmup ? 0 : penalty;
            // Freeze the reference for the entire block. Updating it each step would erase the penalty.
            var anchor = input.Select(row => Probabilities(row, weights)).ToArray();
            var backtracks = 0;
            var rejected = 0;
            for (var step = 0; step < options.StepsPerBlock; step++)
            {
                var current = ObjectiveGradient(input, labels, anchor, weights, effectivePenalty, options.Budget, options.L2);
                var stepSize = options.StepSize;
                var accepted = false;
                for (var attempt = 0; attempt < 30; attempt++)
                {
                    var candidate = weights.Select((row, c) => row.Select((value, j) =>
                        value - stepSize * current.Gradient[c][j]).ToArray()).ToArray();
                    var objective = ObjectiveGradient(input, labels, anchor, candidate, effectivePenalty, options.Budget, options.L2, false);
                    if (double.IsFinite(objective.Loss) && objective.Loss <= current.Loss + 1e-12)
                    {
                        weights = candidate;
                        accepted = true;
                        break;
                    }
                    backtracks++;
                    stepSize *= .5;
                }
                if (!accepted)
                {
                    // The candidate never replaces the checkpoint; full-batch GD has no momentum state.
                    rejected++;
                }
            }
            var measurement = ObjectiveGradient(input, labels, anchor, weights, 0, options.Budget, 0, false);
            if (options.Mode == "AdaptivePi" && !warmup)
            {
                penalty = controller.Update(measurement.Drift);
            }
            trace.Add(new(block, effectivePenalty, options.Mode == "Baseline" ? 0 : penalty,
                measurement.Drift, measurement.Loss, backtracks, rejected, warmup));
        }
        return new(mean, scale, weights, options.FeatureClip, trace.ToArray());
    }

    internal static (double Loss, double[][] Gradient, double Drift) ObjectiveGradient(double[][] input,
        int[] labels, double[][] anchor, double[][] weights, double penalty, double budget, double l2, bool gradient = true)
    {
        var derivatives = weights.Select(row => new double[row.Length]).ToArray();
        var loss = 0.0;
        var drift = 0.0;
        for (var i = 0; i < input.Length; i++)
        {
            var probabilities = Probabilities(input[i], weights);
            // Stable log-softmax avoids truncating the cross-entropy during line search.
            var logits = Logits(input[i], weights);
            var maximum = logits.Max();
            loss += maximum + Math.Log(logits.Sum(value => Math.Exp(value - maximum))) - logits[labels[i]];
            var weightedDifference = 0.0;
            for (var c = 0; c < weights.Length; c++)
            {
                var difference = probabilities[c] - anchor[i][c];
                drift += .5 * difference * difference;
                weightedDifference += probabilities[c] * difference;
            }
            if (gradient)
            {
                for (var c = 0; c < weights.Length; c++)
                {
                    var residual = probabilities[c] - (labels[i] == c ? 1 : 0);
                    residual += penalty / budget * probabilities[c]
                        * (probabilities[c] - anchor[i][c] - weightedDifference);
                    for (var j = 0; j < input[i].Length; j++)
                    {
                        derivatives[c][j] += residual * input[i][j] / input.Length;
                    }
                }
            }
        }
        drift /= input.Length;
        loss = loss / input.Length + penalty / budget * drift;
        for (var c = 0; c < weights.Length; c++)
        {
            // Do not regularize the intercept.
            for (var j = 0; j < weights[c].Length - 1; j++)
            {
                loss += .5 * l2 * weights[c][j] * weights[c][j];
                derivatives[c][j] += l2 * weights[c][j];
            }
        }
        return (loss, derivatives, drift);
    }

    internal static double[] Probabilities(double[] input, double[][] weights)
    {
        var values = Logits(input, weights);
        var maximum = values.Max();
        for (var c = 0; c < values.Length; c++)
        {
            values[c] = Math.Exp(values[c] - maximum);
        }
        var total = values.Sum();
        return values.Select(value => value / total).ToArray();
    }

    private static double[] Logits(double[] input, double[][] weights)
    {
        var values = new double[weights.Length];
        for (var c = 0; c < weights.Length; c++)
        {
            for (var j = 0; j < input.Length; j++)
            {
                values[c] += weights[c][j] * input[j];
            }
        }
        return values;
    }
}
