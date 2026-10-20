namespace AlgoTrader.Technical.ML;

public sealed class TechnicalMlAnalysisService(ITechnicalMlPredictor predictor)
{
    public TechnicalMlAnalysis Analyze(TechnicalMlModel model, TechnicalMlRow row)
    {
        var probability = predictor.Predict(model, row);
        var context = TechnicalMarketContext.Describe(new(row.Symbol, row.AsOf, row.Features, row.SourceSha256 ?? string.Empty));
        return new(model.Id, model.Protocol.TargetId, model.Protocol.HorizonSessions, probability, 100 * probability, context);
    }
}
