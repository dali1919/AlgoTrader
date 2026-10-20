using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

internal static class ResearchBaselineIntegrity
{
    internal static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    internal static void Validate(ResearchBaselineProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        if (string.IsNullOrWhiteSpace(protocol.Id) || protocol.Id.Length > 128
            || protocol.HorizonSessions is < 1 or > 90 || protocol.LookbackSessions is < 5 or > 252
            || !double.IsFinite(protocol.ShockThreshold) || protocol.ShockThreshold <= 0
            || protocol.EmbargoSessions is < 0 or > 252 || protocol.Epochs is < 1 or > 10000
            || !double.IsFinite(protocol.LearningRate) || protocol.LearningRate is <= 0 or > 1
            || !double.IsFinite(protocol.L2) || protocol.L2 < 0 || protocol.MinimumTrainingRows < 10
            || protocol.MinimumClassRows < 1)
        {
            throw new ArgumentException("Invalid frozen research baseline protocol.");
        }
    }
}
