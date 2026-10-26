using AlgoTrader.Ensemble.ML;

namespace AlgoTrader.Fundamental.Research;

public sealed record MetaContextSnapshot(string Symbol, DateTimeOffset DecisionAt, MetaContextValue[] Values, MetaCategoryValue[]? Categories = null);
