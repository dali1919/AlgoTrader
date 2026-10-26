using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class FundamentalSourceTests
{
    [Test]
    public void ParseSec_ReportedTotalCashFlow_DoesNotReplaceItWithComponents()
    {
        const string json = """
        {"cik":2969,"facts":{"us-gaap":{
          "NetCashProvidedByUsedInOperatingActivities":{"units":{"USD":[{"start":"2023-01-01","end":"2023-12-31","val":110,"accn":"a","filed":"2024-02-01","form":"10-K"}]}},
          "NetCashProvidedByUsedInOperatingActivitiesContinuingOperations":{"units":{"USD":[{"start":"2023-01-01","end":"2023-12-31","val":100,"accn":"a","filed":"2024-02-01","form":"10-K"}]}},
          "CashProvidedByUsedInOperatingActivitiesDiscontinuedOperations":{"units":{"USD":[{"start":"2023-01-01","end":"2023-12-31","val":5,"accn":"a","filed":"2024-02-01","form":"10-K"}]}}
        }}}
        """;

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", DateTimeOffset.UtcNow, "original-hash");

        Assert.That(facts.Single(fact => fact.Concept == "OperatingCashFlow").Value, Is.EqualTo(110));
        Assert.That(facts.Single(fact => fact.Concept == "OperatingCashFlow").SourceHash, Is.EqualTo("original-hash"));
    }

    [Test]
    public void ParseSec_UtilityRevenue_UsesTotalOperatingRevenueInsteadOfTaxInclusiveSales()
    {
        const string json = """
        {"cik":753308,"facts":{"us-gaap":{
          "RegulatedAndUnregulatedOperatingRevenue":{"units":{"USD":[{"start":"2023-01-01","end":"2023-12-31","val":200,"accn":"a","filed":"2024-02-01","form":"10-K"}]}},
          "RevenueFromContractWithCustomerIncludingAssessedTax":{"units":{"USD":[{"start":"2023-01-01","end":"2023-12-31","val":230,"accn":"a","filed":"2024-02-01","form":"10-K"}]}}
        }}}
        """;

        var facts = FundamentalSourceParser.ParseSec(json, "0000753308", DateTimeOffset.UtcNow, "hash");

        Assert.That(facts.Single(fact => fact.Concept == "Revenue").Value, Is.EqualTo(200));
    }

    [TestCase(true, "a", 105)]
    [TestCase(false, "a", null)]
    [TestCase(true, "other", null)]
    public void ParseSec_CashFlowComponents_ReconstructsTotalOnlyWithBothInSameFiling(bool includeDiscontinued, string accession, double? expected)
    {
        var discontinued = includeDiscontinued
            ? ",\"CashProvidedByUsedInOperatingActivitiesDiscontinuedOperations\":{\"units\":{\"USD\":[{\"start\":\"2023-01-01\",\"end\":\"2023-12-31\",\"val\":5,\"accn\":\"" + accession + "\",\"filed\":\"2024-02-01\",\"form\":\"10-K\"}]}}"
            : string.Empty;
        var json = "{\"cik\":2969,\"facts\":{\"us-gaap\":{\"NetCashProvidedByUsedInOperatingActivitiesContinuingOperations\":{\"units\":{\"USD\":[{\"start\":\"2023-01-01\",\"end\":\"2023-12-31\",\"val\":100,\"accn\":\"a\",\"filed\":\"2024-02-01\",\"form\":\"10-K\"}]}}" + discontinued + "}}}";

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", DateTimeOffset.Parse("2026-01-01T00:00:00Z"), "hash");

        Assert.That(facts.SingleOrDefault(fact => fact.Concept == "OperatingCashFlow")?.Value, Is.EqualTo(expected));
        Assert.That(facts.All(fact => fact.FirstObservedAt.Year == 2026), Is.True);
    }

    [Test]
    public void ParseAlfred_RequestedVintage_UsesConservativeFollowingDay()
    {
        var observed = DateTimeOffset.Parse("2026-10-26T00:00:00Z");

        var facts = FundamentalSourceParser.ParseAlfred("observation_date,CPIAUCSL_20200101\n2019-11-01,250.5\n",
            "CPIAUCSL", new DateOnly(2020, 1, 1), observed, "hash");

        Assert.That(facts.Single().AvailableFrom, Is.EqualTo(DateTimeOffset.Parse("2020-01-02T06:00:00Z")));
        Assert.That(facts.Single().FirstObservedAt, Is.EqualTo(observed));
    }

    [Test]
    public void ParseAlfred_WrongVintage_RejectsCurrentDataSubstitution()
    {
        Assert.Throws<ArgumentException>(() => FundamentalSourceParser.ParseAlfred(
            "observation_date,CPIAUCSL_20260101\n2019-11-01,250.5\n", "CPIAUCSL", new DateOnly(2020, 1, 1),
            DateTimeOffset.UtcNow, "hash"));
    }

    [Test]
    public void ParseSec_AliasTags_PicksDeclaredPriorityWithoutDoubleCounting()
    {
        const string json = """
        {"cik":320193,"facts":{"us-gaap":{
          "Revenues":{"units":{"USD":[{"start":"2019-01-01","end":"2019-12-31","val":100,"accn":"a","filed":"2020-02-01","form":"10-K"}]}},
          "RevenueFromContractWithCustomerExcludingAssessedTax":{"units":{"USD":[{"start":"2019-01-01","end":"2019-12-31","val":110,"accn":"a","filed":"2020-02-01","form":"10-K"}]}}
        }}}
        """;

        var facts = FundamentalSourceParser.ParseSec(json, "0000320193", DateTimeOffset.UtcNow, "hash");

        Assert.That(facts.Single(fact => fact.Concept == "Revenue").Value, Is.EqualTo(110));
        Assert.That(facts.Single().AvailableFrom, Is.EqualTo(DateTimeOffset.Parse("2020-02-02T05:00:00Z")));
    }
}
