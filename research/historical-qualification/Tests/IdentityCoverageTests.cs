using NUnit.Framework;

namespace HistoricalQualification.Tests;

[TestFixture]
public sealed class IdentityCoverageTests
{
    private static readonly DateTimeOffset Cutoff = DateTimeOffset.Parse("2026-10-30T00:00:00Z");
    private static SecurityInterval Entry(string id, string from, string until, string evidence = "SEC accession") =>
        new(id, "0000886158", "Test", "BBBY", DateOnly.Parse(from), DateOnly.Parse(until), evidence, Cutoff.AddDays(-1));

    [Test]
    public void Resolve_ReusedTicker_ReturnsDifferentSecurities()
    {
        // Arrange
        var registry = new[] { Entry("old", "2010-01-01", "2023-10-01"), Entry("new", "2025-08-29", "2027-01-01") };

        // Act / Assert
        Assert.That(IdentityCoverage.Resolve(registry, "Test", "BBBY", DateOnly.Parse("2022-01-01"), Cutoff), Is.EqualTo("old"));
        Assert.That(IdentityCoverage.Resolve(registry, "Test", "BBBY", DateOnly.Parse("2026-01-01"), Cutoff), Is.EqualTo("new"));
    }

    [Test]
    public void Resolve_OverlappingIdentities_QuarantinesCollision()
    {
        var registry = new[] { Entry("old", "2010-01-01", "2027-01-01"), Entry("new", "2025-08-29", "2027-01-01") };

        Assert.That(IdentityCoverage.Resolve(registry, "Test", "BBBY", DateOnly.Parse("2026-01-01"), Cutoff), Is.EqualTo("Ambiguous"));
    }

    [Test]
    public void Resolve_ExclusiveEnd_DoesNotBridgeGap()
    {
        var registry = new[] { Entry("old", "2010-01-01", "2023-10-01") };

        Assert.That(IdentityCoverage.Resolve(registry, "Test", "BBBY", DateOnly.Parse("2023-10-01"), Cutoff), Is.EqualTo("Unresolved"));
    }

    [Test]
    public void Resolve_FutureEvidence_RefusesUnobservedIdentity()
    {
        var registry = new[] { Entry("old", "2010-01-01", "2023-10-01") with { EvidenceAvailableAt = Cutoff.AddDays(1) } };

        Assert.That(IdentityCoverage.Resolve(registry, "Test", "BBBY", DateOnly.Parse("2022-01-01"), Cutoff), Is.EqualTo("Unresolved"));
    }

    [Test]
    public void Resolve_MissingEvidence_RejectsRegistry()
    {
        var registry = new[] { Entry("old", "2010-01-01", "2023-10-01", "") };

        Assert.Throws<ArgumentException>(() => IdentityCoverage.Resolve(registry, "Test", "BBBY", DateOnly.Parse("2022-01-01"), Cutoff));
    }

    [Test]
    public void Coverage_InternalMissingSession_RefusesCompressedHorizon()
    {
        var expected = new[] { DateOnly.Parse("2023-01-03"), DateOnly.Parse("2023-01-04"), DateOnly.Parse("2023-01-05") };

        Assert.That(IdentityCoverage.Coverage(expected, [expected[0], expected[2]]), Is.EqualTo("MissingSessions"));
    }

    [Test]
    public void Coverage_DuplicateSession_QuarantinesData()
    {
        var dates = new[] { DateOnly.Parse("2023-01-03") };

        Assert.That(IdentityCoverage.Coverage(dates, [dates[0], dates[0]]), Is.EqualTo("DuplicateSessions"));
    }

    [Test]
    public void Coverage_NoExpectedCalendar_RefusesCertification()
    {
        Assert.That(IdentityCoverage.Coverage([], []), Is.EqualTo("CalendarRequired"));
    }

    [Test]
    public void Coverage_UnexpectedSession_RejectsOutOfScopeData()
    {
        var dates = new[] { DateOnly.Parse("2023-01-03") };

        Assert.That(IdentityCoverage.Coverage(dates, [dates[0], dates[0].AddDays(1)]), Is.EqualTo("UnexpectedSessions"));
    }

    [Test]
    public void Coverage_ExactCalendar_AcceptsCompleteCoverage()
    {
        var dates = new[] { DateOnly.Parse("2023-01-03") };

        Assert.That(IdentityCoverage.Coverage(dates, dates), Is.EqualTo("Complete"));
    }
    [Test]
    public void Run_NoHistoricalRegistry_DoesNotCertifyCleanNumericPrices()
    {
        var date = DateOnly.Parse("2023-01-03");
        var series = new CoverageSeries("Test", "BBBY", [date], [date], new string('a', 64), "calendar", true);
        var request = new QualificationRequest(Cutoff, [], [series]);

        var json = System.Text.Json.JsonSerializer.Serialize(QualificationAudit.Run(request));

        Assert.That(json, Does.Contain("IdentityQuarantine"));
    }

    [Test]
    public void Run_UnresolvedTerminalEvents_DoesNotCertifyCompletePrices()
    {
        var date = DateOnly.Parse("2022-01-03");
        var series = new CoverageSeries("Test", "BBBY", [date], [date], new string('a', 64), "calendar", false);
        var request = new QualificationRequest(Cutoff, [Entry("old", "2010-01-01", "2023-10-01")], [series]);

        var json = System.Text.Json.JsonSerializer.Serialize(QualificationAudit.Run(request));

        Assert.That(json, Does.Contain("EventsUnresolved"));
    }

    [Test]
    public void Resolve_SameSecurityDifferentCik_RequiresExplicitSuccession()
    {
        var a = Entry("same", "2010-01-01", "2027-01-01");

        Assert.That(IdentityCoverage.Resolve([a, a with { IssuerCik = "0001130713" }], "Test", "BBBY", DateOnly.Parse("2026-01-01"), Cutoff), Is.EqualTo("Ambiguous"));
    }
    [Test]
    public void Run_CompleteEvidencedScope_ReturnsConditionalQualification()
    {
        var date = DateOnly.Parse("2022-01-03");
        var series = new CoverageSeries("Test", "BBBY", [date], [date], new string('a', 64), "independent calendar", true);

        var json = System.Text.Json.JsonSerializer.Serialize(QualificationAudit.Run(new(Cutoff,
            [Entry("old", "2010-01-01", "2023-10-01")], [series])));

        Assert.That(json, Does.Contain("QualifiedForDeclaredScope"));
    }

    [Test]
    public void Run_TwoIndividuallyResolvedSecurities_QuarantinesStitchedSeries()
    {
        var dates = new[] { DateOnly.Parse("2022-01-03"), DateOnly.Parse("2026-01-05") };
        var series = new CoverageSeries("Test", "BBBY", dates, dates, new string('a', 64), "calendar", true);
        var registry = new[] { Entry("old", "2010-01-01", "2023-10-01"), Entry("new", "2025-08-29", "2027-01-01") };

        var json = System.Text.Json.JsonSerializer.Serialize(QualificationAudit.Run(new(Cutoff, registry, [series])));

        Assert.That(json, Does.Contain("IdentityQuarantine"));
    }

    [Test]
    public void Run_MissingIndependentCalendar_RefusesCoverageQualification()
    {
        var date = DateOnly.Parse("2022-01-03");
        var series = new CoverageSeries("Test", "BBBY", [date], [date], new string('a', 64), "", true);

        var json = System.Text.Json.JsonSerializer.Serialize(QualificationAudit.Run(new(Cutoff,
            [Entry("old", "2010-01-01", "2023-10-01")], [series])));

        Assert.That(json, Does.Contain("CoverageIncomplete"));
    }

    [Test]
    public void Run_InvalidSourceHash_RejectsUntraceableInput()
    {
        var series = new CoverageSeries("Test", "BBBY", [], [], "invalid", "", false);

        Assert.Throws<ArgumentException>(() => QualificationAudit.Run(new(Cutoff, [], [series])));
    }
}
