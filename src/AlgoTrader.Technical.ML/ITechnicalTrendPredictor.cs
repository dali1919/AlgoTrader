namespace AlgoTrader.Technical.ML;

public interface ITechnicalTrendPredictor
{
    double[][] PredictMany(TechnicalTrendModel model, TechnicalMlRow[] rows);
}
