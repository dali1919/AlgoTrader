using AlgoTrader.Fundamental.Research;
using AlgoTrader.Technical.ML;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class StudyPartitionCertificateTests
{
    [Test]
    public void Create_ExternalIssuerOrUnmatureLabel_RejectsTrainingContamination()
    {
        var boundary = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var training = new TechnicalMlRow("AAPL", boundary.AddDays(-20), [1], boundary.AddDays(-5), .02, true, .02, null, "source");
        var calibration = training with
        {
            AsOf = boundary.AddDays(1),
            LabelEndAt = boundary.AddDays(10)
        };
        var valid = StudyPartitionCertificate.Create([training], [calibration], ["AAPL"], boundary, boundary.AddDays(20));

        Assert.That(valid.TrainingRows, Is.EqualTo(1));
        Assert.That(valid.TrainingSha256, Has.Length.EqualTo(64));
        Assert.Throws<InvalidDataException>(() => StudyPartitionCertificate.Create([training with { Symbol = "XOM" }], [calibration], ["AAPL"], boundary, boundary.AddDays(20)));
        Assert.Throws<InvalidDataException>(() => StudyPartitionCertificate.Create([training with { LabelEndAt = boundary }], [calibration], ["AAPL"], boundary, boundary.AddDays(20)));
        Assert.Throws<InvalidDataException>(() => StudyPartitionCertificate.Create([training], [calibration with { LabelEndAt = boundary.AddDays(20) }], ["AAPL"], boundary, boundary.AddDays(20)));
        Assert.Throws<InvalidDataException>(() => StudyPartitionCertificate.Create([training], [calibration, calibration], ["AAPL"], boundary, boundary.AddDays(20)));
    }
}
