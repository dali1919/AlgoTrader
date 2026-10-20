namespace AlgoTrader.Prediction;

public sealed record StaticTechnicalVariable(double? RawValue, double? Score, string Role, string? Reason = null, double? ContextScore = null);
