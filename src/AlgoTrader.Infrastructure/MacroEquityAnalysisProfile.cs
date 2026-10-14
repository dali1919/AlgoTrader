using AlgoTrader.DocumentProcessing;
namespace AlgoTrader.Infrastructure;

public static class MacroEquityAnalysisProfile
{
    public const string MacroVersion = "macro-monthly-v1";
    public const string EquityVersion = "equity-annual-reported-v1";
    public static string MacroConfigurationHash { get; } = ContentFingerprint.ComputeSha256Hex("monthly:ALFRED:FEDFUNDS-percent:UNRATE-percent:CPIAUCSL-index:yoy-13-contiguous:rate-regime-delta:conflicting-vintage-unavailable-v1");
    public static string EquityConfigurationHash { get; } = ContentFingerprint.ComputeSha256Hex("annual-reported:us-gaap:period-matched:positive-denominators:net-margin:diluted-eps:book-per-share:no-currency-conversion:no-ttm:no-price-share-class-mapping-v1");
}
