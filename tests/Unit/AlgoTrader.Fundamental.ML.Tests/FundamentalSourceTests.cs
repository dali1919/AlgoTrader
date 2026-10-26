using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class FundamentalSourceTests
{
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
