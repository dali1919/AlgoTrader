namespace AlgoTrader.Fundamental.Research;

public sealed record MacroMetaObservation(string Symbol, DateTimeOffset DecisionAt, string Fold, string Cohort,
    int Class, double[] Technical, double[] Fundamental, double[]? Macro, double[] TechnicalFundamental,
    double[]? TechnicalFundamentalMacro, string? MacroModelId, string TwoExpertModelId, string ThreeExpertModelId, string MacroFeatureId, string? UnavailableReason);
