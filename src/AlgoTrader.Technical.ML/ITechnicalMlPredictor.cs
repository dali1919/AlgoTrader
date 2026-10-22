namespace AlgoTrader.Technical.ML;

public interface ITechnicalMlPredictor
{
    double[] PredictMany(TechnicalMlModel model, TechnicalMlRow[] rows);

    double Predict(TechnicalMlModel model, TechnicalMlRow row);
}
