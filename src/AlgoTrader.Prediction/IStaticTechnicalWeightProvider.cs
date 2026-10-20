namespace AlgoTrader.Prediction;

public interface IStaticTechnicalWeightProvider
{
    StaticTechnicalWeightSnapshot GetSnapshot(StaticTechnicalContext context);
}
