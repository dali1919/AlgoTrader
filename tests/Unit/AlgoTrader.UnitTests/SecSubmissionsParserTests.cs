using AlgoTrader.Infrastructure;

namespace AlgoTrader.UnitTests;

public sealed class SecSubmissionsParserTests
{
    private const string Payload = """
        {"cik":"0000320193","filings":{"recent":{"accessionNumber":["0000320193-24-000123"],"form":["10-K"],"filingDate":["2024-11-01"],"primaryDocument":["report.htm"],"reportDate":["2024-09-30"]}}}
        """;

    [Test]
    public void Parse_MissingIntradayPublication_UsesConservativeFiledDateBoundaryAndOfficialArchiveIdentity()
    {
        var report = SecSubmissionsParser.Parse(Payload, "0000320193").Single();

        Assert.That(report.PublishedAtUtc, Is.EqualTo(new DateTimeOffset(2024, 11, 2, 0, 0, 0, TimeSpan.Zero).AddTicks(-1)));
        Assert.That(report.PublicationBasis, Is.EqualTo("sec-filed-date-end-of-day"));
        Assert.That(report.FiscalPeriodEnd, Is.EqualTo(new DateOnly(2024, 9, 30)));
        Assert.That(report.PrimaryUrl, Is.EqualTo("https://www.sec.gov/Archives/edgar/data/320193/000032019324000123/report.htm"));
        Assert.That(SecSubmissionsParser.Parse(Payload.Replace("10-K", "8-K", StringComparison.Ordinal), "0000320193"), Is.Empty);
    }

    [TestCase("report.htm", "../report.htm")]
    [TestCase("report.htm", "file/path.htm")]
    [TestCase("2024-09-30", "2025-09-30")]
    [TestCase("[\"10-K\"]", "[]")]
    public void Parse_MisalignedOrUnsafeOfficialPayload_RejectsUnknownEvidence(string oldValue, string newValue)
    {
        Assert.Throws<ArgumentException>(() => SecSubmissionsParser.Parse(Payload.Replace(oldValue, newValue, StringComparison.Ordinal), "0000320193"));
        Assert.Throws<ArgumentException>(() => SecSubmissionsParser.Parse(Payload, "0000000001"));
        Assert.Throws<ArgumentException>(() => SecSubmissionsParser.Parse("{}", "0000320193"));
        Assert.Throws<ArgumentException>(() => SecSubmissionsParser.Parse(Payload, "0000320193", 26));
    }
}
