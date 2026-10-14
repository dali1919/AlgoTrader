using System.Text.Json;
using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public sealed record TrainEventModelRequest(string Category, DateTimeOffset Cutoff, TrainingOptions? Options, string? DatasetVersionId = null);

