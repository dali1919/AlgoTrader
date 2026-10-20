namespace AlgoTrader.MachineLearning;

public sealed record MlPromotionPolicy(int MinimumRows = 200, int MinimumSessions = 60, int MinimumAssets = 2,
    int BlockSessions = 20, int BootstrapReplicates = 2000, int Seed = 1919)
{
    public void Validate()
    {
        if (MinimumRows < 2 || MinimumSessions < 2 || MinimumAssets < 1 || BlockSessions < 1 || BootstrapReplicates < 100)
        {
            throw new ArgumentException("Positive support and session-block bootstrap settings are required.");
        }
    }
}
