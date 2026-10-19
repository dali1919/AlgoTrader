using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("QuantSupplement")]
[Category("Offline")]
public sealed class FinancialConventionSupplementTests
{
    private static readonly DateTimeOffset Session = new(2020, 3, 12, 20, 0, 0, TimeSpan.Zero);

    [TestCase("instrument")]
    [TestCase("catalog")]
    [TestCase("currency")]
    [TestCase("bar-size")]
    [TestCase("split")]
    [TestCase("dividend")]
    [TestCase("close")]
    [Property("Requirement", "DBR-063")]
    public void Select_IdenticalQuotesWithIncompatibleFinancialMetadata_RejectsBothInputOrders(string defect)
    {
        // Arrange: equal numeric prices are insufficient financial agreement.
        var asset = new MarketDataAsset("SPY", "SPY fixture", "USD", "US", "ETF",
            new Dictionary<string, string> { ["Primary"] = "SPY", ["Backup"] = "SPY" }, Instrument:
            new("spy", "SPY", "SPY", "USD", "ARCX", "America/New_York", "ETF", "US_EQUITY"))
        {
            PriceReconciliation = new(0, 0, MinimumProviderCount: 2, RequireKnownCloseConvention: true)
        };
        var primary = new NativeMarketObservation("primary", "SPY", "Primary", Session, Session.AddDays(1),
            100, 100, 100, 100, 1, "spy", "catalog", "1d", "Raw", "fixture-primary", CloseConvention: "ExchangeEndOfDay");
        var backup = primary with { VersionId = "backup", Provider = "Backup", ContentHash = "fixture-backup" };
        backup = defect switch
        {
            "instrument" => backup with { InstrumentId = "other-etf" },
            "catalog" => backup with { CatalogVersionId = "other-catalog" },
            "bar-size" => backup with { BarSize = "1w" },
            "split" => backup with { Adjustment = "SplitAdjusted" },
            "dividend" => backup with { Adjustment = "SplitAndDividendAdjusted" },
            "close" => backup with { CloseConvention = "ConsolidatedDaily" },
            _ => backup
        };
        if (defect == "currency")
        {
            asset = asset with { Currency = "EUR" };
        }

        // Act / Assert
        foreach (var rows in new[] { new[] { primary, backup }, new[] { backup, primary } })
        {
            if (defect == "currency")
            {
                Assert.Throws<ArgumentException>(() => StoredMarketRevisionSelector.Select(rows, asset, Session, Session.AddDays(1)));
            }
            else
            {
                Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(rows, asset, Session, Session.AddDays(1)));
            }
        }
    }
}
