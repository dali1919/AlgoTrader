using AlgoTrader.Domain;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.HostV6;

public sealed record NativeTechnicalInput(TechnicalMlSeries Series, NativeMarketObservation[] Sources,
    string CloseConvention, string CatalogId, string CalendarSha256, string[] CalendarVersionIds, string SelectionPolicy,
    string TemporalMode, DateTimeOffset DecisionAt, DateTimeOffset KnownThrough, string Sha256);
