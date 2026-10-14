namespace AlgoTrader.Domain;

public static class TrainingDatasetIntegrity
{
    public static TrainingDatasetSnapshot Canonicalize(TrainingDatasetSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Require(ValidText(snapshot.Id, 128) && ValidText(snapshot.CatalogVersionId, 128)
            && ValidText(snapshot.InstrumentId, 128) && ValidText(snapshot.Category, 100), "Invalid dataset identity.");
        Require(snapshot.FeatureSchema is not null && snapshot.OutcomeDefinition is not null,
            "Feature schema and outcome definition are required.");
        var schema = snapshot.FeatureSchema!;
        var definition = snapshot.OutcomeDefinition!;
        Require(ValidText(schema.Id, 128) && ValidText(schema.Definition, 4000)
            && schema.FeatureNames is { Length: > 0 and <= 128 }
            && schema.FeatureNames.All(name => ValidText(name, 128))
            && schema.FeatureNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() == schema.FeatureNames.Length,
            "Invalid ordered feature schema.");
        Require(ValidText(definition.Id, 128) && ValidText(definition.Definition, 4000)
            && definition.HorizonDays is > 0 and <= 365, "Invalid outcome definition.");
        Require(snapshot.Observations is { Length: > 0 and <= 5000 } && snapshot.Labels is { Length: <= 5000 },
            "Invalid dataset size.");
        var keys = new HashSet<(string EventId, long AsOf)>();
        foreach (var observation in snapshot.Observations)
        {
            Require(observation is not null && ValidText(observation.EventId, 150)
                && observation.AvailableAt <= observation.AsOf
                && observation.Values is not null && observation.Values.Length == schema.FeatureNames!.Length
                && observation.Values.All(double.IsFinite), "Invalid or future feature observation.");
            Require(keys.Add((observation!.EventId, observation.AsOf.UtcTicks)), "Duplicate feature observation.");
        }

        var labelKeys = new HashSet<(string EventId, long AsOf)>();
        foreach (var label in snapshot.Labels!)
        {
            Require(label is not null && keys.Contains((label.EventId, label.AsOf.UtcTicks))
                && label.AsOf.UtcTicks <= DateTimeOffset.MaxValue.UtcTicks - TimeSpan.FromDays(definition.HorizonDays).Ticks
                && label.OutcomeKnownAt >= label.AsOf.AddDays(definition.HorizonDays)
                && label.AvailableAt >= label.OutcomeKnownAt
                && (!label.ForwardReturn.HasValue || double.IsFinite(label.ForwardReturn.Value))
                && (label.EvidenceUrl is null || ValidText(label.EvidenceUrl, 2000)), "Invalid or orphan outcome label.");
            Require(labelKeys.Add((label!.EventId, label.AsOf.UtcTicks)), "Duplicate outcome label.");
        }

        return snapshot with
        {
            EvidenceLinks = snapshot.EvidenceLinks is null ? null : EventEvidenceIntegrity.ValidateLinks(snapshot),
            FeatureSchema = schema with
            {
                FeatureNames = schema.FeatureNames!.ToArray()
            },
            Observations = snapshot.Observations.Select(row => row with
            {
                AsOf = row.AsOf.ToUniversalTime(),
                AvailableAt = row.AvailableAt.ToUniversalTime(),
                Values = row.Values.Select(value => value == 0 ? 0.0 : value).ToArray()
            }).OrderBy(row => row.AsOf).ThenBy(row => row.EventId, StringComparer.Ordinal).ToArray(),
            Labels = snapshot.Labels.Select(row => row with
            {
                AsOf = row.AsOf.ToUniversalTime(),
                OutcomeKnownAt = row.OutcomeKnownAt.ToUniversalTime(),
                AvailableAt = row.AvailableAt.ToUniversalTime(),
                ForwardReturn = row.ForwardReturn == 0 ? 0.0 : row.ForwardReturn
            }).OrderBy(row => row.AsOf).ThenBy(row => row.EventId, StringComparer.Ordinal).ToArray()
        };
    }

    private static bool ValidText(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim()
        && !value.Any(char.IsControl);

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new ArgumentException(message);
        }
    }
}
