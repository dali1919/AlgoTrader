using AlgoTrader.Fundamental.Research;
using AlgoTrader.Technical.ML;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class StudyDataCertificateTests
{
    [Test]
    public void VerifyLabels_ChangedReturnOrMaturityOrMissingRow_RejectsCorruptedDataset()
    {
        // Arrange
        var start = new DateTimeOffset(2010, 1, 1, 21, 0, 0, TimeSpan.Zero);
        var bars = Enumerable.Range(0, 300).Select(index => new TechnicalMlBar(
            DateOnly.FromDateTime(start.AddDays(index).DateTime), start.AddDays(index), 100, 110, 90, 102)).ToArray();
        var series = new TechnicalMlSeries("AAPL", "SplitAdjustedOHLCNoDividends", bars);
        var protocol = new TechnicalTrendProtocol("Short", 5, [-.01, .01], Classes: ["Down", "Stable", "Up"]);
        var rows = TechnicalMlDataset.Build(series, protocol.ReturnProtocol).Where(row => row.ForwardReturn.HasValue).ToArray();

        // Act / Assert
        Assert.That(StudyDataCertificate.VerifyLabels(series, protocol, rows, null, start.AddDays(400)), Is.EqualTo(rows.Length));
        Assert.Throws<InvalidDataException>(() => StudyDataCertificate.VerifyLabels(series, protocol,
            rows.Select((row, index) => index == 0 ? row with { ForwardReturn = .9 } : row).ToArray(), null, start.AddDays(400)));
        Assert.Throws<InvalidDataException>(() => StudyDataCertificate.VerifyLabels(series, protocol,
            rows.Select((row, index) => index == 0 ? row with { LabelEndAt = row.AsOf } : row).ToArray(), null, start.AddDays(400)));
        Assert.Throws<InvalidDataException>(() => StudyDataCertificate.VerifyLabels(series, protocol, rows.Skip(1).ToArray(), null, start.AddDays(400)));
        Assert.Throws<InvalidDataException>(() => StudyDataCertificate.VerifyLabels(series, protocol, rows.Append(rows[0]).ToArray(), null, start.AddDays(400)));
    }
}
