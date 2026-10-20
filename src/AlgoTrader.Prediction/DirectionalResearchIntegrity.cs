using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

internal static class DirectionalResearchIntegrity
{
    internal static void Validate(DirectionalResearchProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        ResearchBaselineIntegrity.Validate(new(protocol.Id, protocol.HorizonSessions, protocol.LookbackSessions,
            EmbargoSessions: protocol.EmbargoSessions, Epochs: protocol.Epochs, LearningRate: protocol.LearningRate,
            L2: protocol.L2, MinimumTrainingRows: protocol.MinimumTrainingRows, MinimumClassRows: protocol.MinimumClassRows));
        if (protocol.TrendSessions < 5 || protocol.TrendSessions > protocol.LookbackSessions
            || !double.IsFinite(protocol.MinimumMove) || protocol.MinimumMove is <= 0 or > 0.5
            || !double.IsFinite(protocol.VolatilityMultiplier) || protocol.VolatilityMultiplier is < 0 or > 10
            || !double.IsFinite(protocol.TrendMultiplier) || protocol.TrendMultiplier is < 0 or > 10)
        {
            throw new ArgumentException("Invalid adaptive stability protocol.");
        }
    }
}
