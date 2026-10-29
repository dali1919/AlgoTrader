using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;
using NativeProspective;
using NUnit.Framework;

namespace NativeProspectiveTests;

public sealed class CampaignTests
{
    private ProspectiveRegistration _registration = null!;
    private TechnicalMlBar[] _bars = null!;
    private string[] _symbols = null!;

    [OneTimeSetUp]
    public void FitSyntheticNativeCandidate()
    {
        _symbols = ["ORCL", "CSCO", "COP", "SLB", "MRK", "AMGN", "CL", "KMB", "DE", "MCD", "TJX", "D", "ECL", "SHW", "VZ", "T"];
        var first = new DateOnly(2020, 1, 2);
        var days = Enumerable.Range(0, 2100).Select(first.AddDays).Select(date => date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
            ? new CalendarDay(date, null, null, "SyntheticWeekend") : new CalendarDay(date, At(date, 13), At(date, 20))).ToArray();
        _bars = days.Where(day => day.CloseUtc is not null).Select((day, index) =>
        {
            var close = 100 + 30 * Math.Sin(index * .14);
            return new TechnicalMlBar(day.Date, day.CloseUtc!.Value, 100 + 30 * Math.Sin((index - 1) * .14),
                140, 60, close, 1000, false);
        }).ToArray();
        var fitBoundary = DateTimeOffset.Parse("2025-01-01T00:00:00Z");
        var dataThrough = fitBoundary.AddMinutes(30);
        var settings = new ProspectiveSettings("native-lightgbm-short-prospective-v1", new(2025, 1, 2), 126,
            fitBoundary, At(first, 0), _symbols, 5, 2);
        var protocol = new TechnicalTrendProtocol("Short", 5, [-.03, -.01, .01, .03]);
        var inputs = _symbols.Select(symbol => Input(symbol, dataThrough, false)).ToArray();
        var rows = inputs.SelectMany(input => TechnicalMlDataset.Build(input.Series, protocol.ReturnProtocol)).ToArray();
        var split = TechnicalMlSplit.Create(rows, fitBoundary.AddYears(-2), fitBoundary, dataThrough, dataThrough);
        var model = new TechnicalTrendTrainer().Train(split, protocol, TechnicalMlAlgorithm.LightGbm,
            MlContentIdentity.Compute(inputs.Select(input => input.Sha256).ToArray()));
        var request = new NativeTechnicalTrainingRequest(_symbols, settings.From, dataThrough, fitBoundary.AddYears(-2), fitBoundary,
            [protocol], TechnicalMlAlgorithm.LightGbm);
        var bundle = new NativeTechnicalModel(request, new([protocol.Freeze()], [model]), inputs, fitBoundary.AddMinutes(40));
        var artifact = MlModelArtifact.Create(NativeTechnicalPipeline.EngineId, MlContentIdentity.Compute(new[] { protocol.TargetId }),
            TechnicalFeatureBuilder.SchemaId, model.CalibrationKnowledgeThrough, JsonSerializer.SerializeToUtf8Bytes(bundle));
        var reference = new ReferenceSourceVintage("synthetic", "SyntheticTest", "https://example.org/calendar", fitBoundary.AddDays(-1),
            fitBoundary.AddDays(-1), new string('a', 64), first, days[^1].Date);
        var calendar = new TradingCalendarSnapshot("synthetic", "US_EQUITY", "UTC", "SyntheticTestOnly", first, days[^1].Date, days, [reference]);
        _registration = new(ProspectiveJson.Encode(settings), new string('a', 40), artifact.Id, bundle, calendar, fitBoundary.AddHours(1));
    }

    [Test]
    public void Campaign_RegisterIssueRestartAndMature_UsesExactFrozenNativeForecasts()
    {
        WithCampaign((campaign, clock, path) =>
        {
            campaign.Register(_registration);
            clock.Now = DateTimeOffset.Parse("2025-01-02T21:00:00Z");
            campaign.Issue(Panel(clock.Now));
            Assert.Throws<InvalidOperationException>(() => campaign.Issue(Panel(clock.Now)));
            var reopened = new ProspectiveCampaign(path, clock);
            Assert.That(Status(reopened, 0), Is.EqualTo("Immature"));
            clock.Now = DateTimeOffset.Parse("2025-01-09T19:59:59Z");
            reopened.Settle(_symbols.Select(symbol => Input(symbol, clock.Now, true)).ToArray());
            Assert.That(Status(reopened, 0), Is.EqualTo("Immature"));
            clock.Now = DateTimeOffset.Parse("2025-01-09T21:00:00Z");
            reopened.Settle(_symbols.Select(symbol => Input(symbol, clock.Now, true)).ToArray());
            Assert.That(Status(reopened, 0), Is.EqualTo("MatureScored"));
            var snapshot = JsonSerializer.SerializeToElement(reopened.Snapshot(), ProspectiveJson.Options);
            Assert.That(snapshot.GetProperty("outcomes")[0].GetProperty("labels").GetArrayLength(), Is.EqualTo(16));
            Assert.That(snapshot.GetProperty("predictiveValidation").GetString(), Is.EqualTo("NotEstablished"));
        });
    }

    [TestCase("Historical")]
    [TestCase("WrongModel")]
    [TestCase("Probability")]
    [TestCase("Partial")]
    [TestCase("CapturedLater")]
    [TestCase("ChangedCalendar")]
    public void Issue_InvalidNativeEvidence_RefusesAtomicPanel(string corruption)
    {
        WithCampaign((campaign, clock, _) =>
        {
            campaign.Register(_registration);
            clock.Now = DateTimeOffset.Parse("2025-01-02T21:00:00Z");
            var panel = Panel(clock.Now);
            if (corruption == "Historical")
            {
                panel[0] = panel[0] with { Request = panel[0].Request with { TemporalMode = "HistoricalReconstruction" } };
            }
            else if (corruption == "WrongModel")
            {
                panel[0] = panel[0] with { ModelArtifactId = new string('0', 64) };
            }
            else if (corruption == "Probability")
            {
                panel[0].Forecast.Horizons[0].Probabilities["Neutral"] = 1;
            }
            else if (corruption == "ChangedCalendar")
            {
                var input = panel[0].Input with { CalendarSha256 = "changed", Sha256 = string.Empty };
                panel[0] = panel[0] with { Input = input with { Sha256 = MlContentIdentity.Compute(input) } };
            }
            else if (corruption == "CapturedLater")
            {
                var input = panel[0].Input;
                input.Sources[0] = input.Sources[0] with { RecordedAtUtc = clock.Now.AddHours(1) };
                input = input with { Sha256 = string.Empty };
                panel[0] = panel[0] with { Input = input with { Sha256 = MlContentIdentity.Compute(input) } };
            }
            else
            {
                panel = panel.Skip(1).ToArray();
            }
            Assert.Throws<InvalidDataException>(() => campaign.Issue(panel));
            Assert.That(Status(campaign, 0), Is.EqualTo("AwaitingIssue"));
        });
    }

    [Test]
    public void Register_AfterFirstDecision_RefusesAndMissingDateCannotBeBackfilled()
    {
        WithCampaign((campaign, clock, _) =>
        {
            clock.Now = DateTimeOffset.Parse("2025-01-02T21:00:00Z");
            Assert.Throws<InvalidDataException>(() => campaign.Register(_registration));
            clock.Now = _registration.RegisteredAt;
            campaign.Register(_registration);
            clock.Now = DateTimeOffset.Parse("2025-01-03T13:00:00Z");
            Assert.That(Status(campaign, 0), Is.EqualTo("Missed"));
            Assert.Throws<InvalidDataException>(() => campaign.Issue(Panel(clock.Now.AddHours(-1))));
        });
    }

    private NativeTechnicalPrediction[] Panel(DateTimeOffset now) => _symbols.Select(symbol =>
    {
        var input = Input(symbol, now, true);
        var frame = TechnicalFeatureBuilder.Build(input.Series)[^1];
        var request = new NativeTechnicalPredictionRequest(ProspectiveCampaign.RequestId("native-lightgbm-short-prospective-v1",
            input.Series.Bars[^1].Session, symbol), _registration.ModelArtifactId, symbol, _registration.Bundle.Request.From, now);
        var forecast = new TechnicalTrendAnalysisService(new TechnicalTrendPredictor()).Analyze(_registration.Bundle.ModelSet, input.Series, frame.AsOf);
        return new NativeTechnicalPrediction(request.RequestId, MlContentIdentity.Compute(request), _registration.ModelArtifactId,
            now, request, "HistoricalReconstruction", input, frame, forecast);
    }).ToArray();

    private NativeTechnicalInput Input(string symbol, DateTimeOffset now, bool strict)
    {
        var bars = _bars.Where(bar => bar.AvailableAt <= now).ToArray();
        var sources = bars.Select((bar, index) => new NativeMarketObservation("synthetic-" + index, symbol, "Alpaca", bar.AvailableAt,
            now, bar.Open, bar.High, bar.Low, bar.Close, bar.Volume!.Value, "synthetic", "synthetic", "1d", "SplitAdjusted", "synthetic",
            CloseConvention: "ConsolidatedDaily")).ToArray();
        var input = new NativeTechnicalInput(new(symbol, "SplitAdjustedOHLCNoDividends", bars), sources,
            "ConsolidatedDaily", "synthetic", "synthetic", ["synthetic"], "synthetic",
            strict ? "StrictObservedAsOf" : "HistoricalReconstruction", now, now, string.Empty);
        return input with { Sha256 = MlContentIdentity.Compute(input) };
    }

    private void WithCampaign(Action<ProspectiveCampaign, TestClock, string> test)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var clock = new TestClock { Now = _registration.RegisteredAt };
        try
        {
            test(new(path, clock), clock, path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string? Status(ProspectiveCampaign campaign, int index) => JsonSerializer.SerializeToElement(campaign.Snapshot(), ProspectiveJson.Options)
        .GetProperty("schedule")[index].GetProperty("status").GetString();

    private static DateTimeOffset At(DateOnly date, int hour) => new(date.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);
}
