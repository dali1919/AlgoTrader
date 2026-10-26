using AlgoTrader.Fundamental.Features;

namespace AlgoTrader.Fundamental.ML;

public sealed record FundamentalTrainingRow(FundamentalFeatureSnapshot Features, DateTimeOffset LabelAvailableAt, int Class);
