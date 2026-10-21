namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendSelectionDecision(string Mode, string Reason, double InverseTemperature,
    int FittingRows, int ValidationRows, int ValidationDates, int[] FittingClassSupport, int[] ValidationClassSupport,
    DateTimeOffset? FittingKnowledgeThrough, DateTimeOffset? ValidationStart, DateTimeOffset? ValidationKnowledgeThrough,
    TechnicalTrendCandidateScore[] Candidates);
