namespace AlgoTrader.Fundamental.Research;

public sealed record FundamentalStudyFold(string Id, DateTimeOffset CalibrationStart,
    DateTimeOffset WeightSelectionStart, DateTimeOffset TestStart, DateTimeOffset TestEnd);
