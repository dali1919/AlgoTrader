using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

public static class DatasetEventModelTrainer
{
    public static ModelArtifact Train(TrainingDatasetSnapshot snapshot, DateTimeOffset cutoff, TrainingOptions? options = null)
    {
        var canonical = TrainingDatasetIntegrity.Canonicalize(snapshot);
        var labels = canonical.Labels.Where(label => label.OutcomeKnownAt <= cutoff && label.AvailableAt <= cutoff)
            .ToDictionary(label => (label.EventId, label.AsOf.UtcTicks));
        var rows = canonical.Observations.Where(row => row.AsOf <= cutoff && row.AvailableAt <= cutoff
            && labels.ContainsKey((row.EventId, row.AsOf.UtcTicks))).Select(row =>
        {
            var label = labels[(row.EventId, row.AsOf.UtcTicks)];
            // Repeated observations of an event remain distinct at different timestamps.
            var observationId = JsonSerializer.Serialize(new
            {
                row.EventId,
                AsOfTicks = row.AsOf.UtcTicks
            });
            return new EventFeatureRow(observationId, row.AsOf, label.AvailableAt, canonical.Category,
                row.Values, label.Occurred, label.ForwardReturn, label.EvidenceUrl);
        }).ToArray();
        var model = EventProbabilityTrainer.Train(canonical.Category, rows, cutoff, options);
        var contentHash = Hash(JsonSerializer.Serialize(canonical));
        var manifest = new ModelDatasetManifest(canonical.Id, contentHash, canonical.FeatureSchema.Id,
            canonical.OutcomeDefinition.Id, canonical.CatalogVersionId, canonical.InstrumentId,
            canonical.OutcomeDefinition.HorizonDays,
            canonical.EvidenceLinks?.Select(link => link.Validation.Id).Distinct(StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.Ordinal).ToArray(), canonical.OutcomeDefinition.HorizonUnit);
        return model with
        {
            DatasetManifest = manifest,
            TrainingDataHash = Hash(model.TrainingDataHash + "|" + contentHash)
        };
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
