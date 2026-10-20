namespace AlgoTrader.Prediction;

public sealed record StaticForwardValidationEvidence(DateTimeOffset ValidationStart, DateTimeOffset ValidationEnd,
    DateTimeOffset OutcomeKnowledgeThrough, int Rows, double Brier, double BaselineBrier, double LogLoss,
    double Coverage, string SelectionStatus);
