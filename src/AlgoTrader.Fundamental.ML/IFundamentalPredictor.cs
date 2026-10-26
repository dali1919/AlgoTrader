using AlgoTrader.Fundamental.Features;

namespace AlgoTrader.Fundamental.ML;

public interface IFundamentalPredictor
{
    FundamentalPrediction Predict(FundamentalModelArtifact model, FundamentalFeatureSnapshot features);
    FundamentalPrediction[] PredictMany(FundamentalModelArtifact model, FundamentalFeatureSnapshot[] features);
}
