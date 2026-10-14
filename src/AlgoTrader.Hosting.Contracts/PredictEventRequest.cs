using System.Text.Json;
using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public sealed record PredictEventRequest(string ModelId, DateTimeOffset AsOf, double[] Features, string? FeatureSchemaId = null);

