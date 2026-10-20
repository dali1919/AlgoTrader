namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlAnalysis(string ModelId, string TargetId, int HorizonSessions,
    double Probability, double TechnicalScore, TechnicalMarketContext Context,
    string Reliability = "PastCalibratedEstimateNotProspectivelyValidated");
