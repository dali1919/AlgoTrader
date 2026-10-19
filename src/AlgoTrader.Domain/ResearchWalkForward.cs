namespace AlgoTrader.Domain;

public static class ResearchWalkForward
{
    public static PurgedResearchFold Select(TrainingDatasetSnapshot dataset, DateTimeOffset trainingStart,
        DateTimeOffset testStart, DateTimeOffset testEnd, TimeSpan embargo)
    {
        if (trainingStart >= testStart || testStart >= testEnd || embargo < TimeSpan.Zero
            || embargo.Ticks > testStart.UtcTicks || testStart - trainingStart < embargo)
        {
            throw new ArgumentException("Require ordered chronological windows and a bounded nonnegative pre-test embargo.");
        }
        var canonical = TrainingDatasetIntegrity.Canonicalize(dataset);
        var labels = canonical.Labels.ToDictionary(row => (row.EventId, row.AsOf));
        var trainingEnd = testStart - embargo;
        // Training never uses post-test rows. Purge overlapping closed label intervals and late label releases.
        var training = canonical.Observations.Where(row => row.AsOf >= trainingStart && row.AsOf < trainingEnd
            && labels.TryGetValue((row.EventId, row.AsOf), out var label)
            && label.OutcomeKnownAt < testStart && label.AvailableAt < testStart)
            .Select(row => new TrainingSampleKey(row.EventId, row.AsOf)).ToArray();
        var test = canonical.Observations.Where(row => row.AsOf >= testStart && row.AsOf < testEnd)
            .Select(row => new TrainingSampleKey(row.EventId, row.AsOf)).ToArray();
        if (training.Length == 0 || test.Length == 0)
        {
            throw new ArgumentException("A research fold requires both eligible training and test observations.");
        }
        return new(training, test);
    }
}
