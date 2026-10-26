namespace AlgoTrader.Fundamental.Research;

public sealed record FundamentalStudyObservation(string Symbol, DateTimeOffset DecisionAt, DateTimeOffset LabelAvailableAt,
    string Fold, string Cohort, string Horizon, string TargetId, int Class, double[] Reference,
    double[] TechnicalRaw, double[] Technical, double[] FundamentalRaw, double[] Fundamental,
    double[] Combined, double TechnicalWeight, string TechnicalModelId, string FundamentalModelId,
    string FeatureSnapshotId, string ServedMode);
