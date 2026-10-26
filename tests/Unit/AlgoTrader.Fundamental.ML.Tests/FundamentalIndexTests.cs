using AlgoTrader.Fundamental.Features;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class FundamentalIndexTests
{
    [Test]
    public void Read_CachedSourceStates_MatchesFullAsOfReaderAcrossBoundaries()
    {
        var start = DateTimeOffset.Parse("2020-01-01T00:00:00Z");
        var facts = Enumerable.Range(0, 30).Select(index => new FundamentalFactVersion("US-MACRO", "CPIAUCSL", "level",
            null, new DateOnly(2019, 12, 1), 100 + index, start.AddDays(index * 30), start.AddYears(6), index.ToString(), "hash")).ToArray();
        var cached = new FundamentalAsOfIndex(facts, FundamentalKnowledgeMode.HistoricalReconstruction);

        foreach (var day in new[] { -1, 0, 1, 29, 30, 31, 600, 601 })
        {
            var cutoff = start.AddDays(day);
            Assert.That(cached.Read("US-MACRO", cutoff), Is.EqualTo(FundamentalAsOfReader.Read(facts, "US-MACRO", cutoff,
                FundamentalKnowledgeMode.HistoricalReconstruction)));
        }
    }
}
