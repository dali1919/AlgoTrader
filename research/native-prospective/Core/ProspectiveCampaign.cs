using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;
using NativeWalkForward;

namespace NativeProspective;

public sealed class ProspectiveCampaign
{
    private readonly ProspectiveLedger _ledger;
    private readonly TimeProvider _clock;

    public ProspectiveCampaign(string path, TimeProvider? clock = null)
    {
        _ledger = new(path);
        _clock = clock ?? TimeProvider.System;
    }

    public ProspectiveRegistration Registration => ProspectiveJson.Decode<ProspectiveRegistration>(
        _ledger.ReadAll().Single(row => row.Kind == "registration").Payload);

    public static CalendarDay[] Schedule(ProspectiveRegistration registration)
    {
        var settings = ProspectiveSettings.Parse(registration.ProtocolJson);
        var sessions = registration.Calendar.Days.Where(day => day.CloseUtc is not null && day.Date >= settings.FirstSession)
            .OrderBy(day => day.Date).Take(settings.DecisionSessions + settings.HorizonSessions).ToArray();
        if (sessions.Length != 131 || sessions[0].Date != settings.FirstSession)
        {
            throw new InvalidDataException("A frozen complete calendar for126decision dates plus5label sessions is required.");
        }
        return sessions;
    }

    public void Register(ProspectiveRegistration registration)
    {
        var now = _clock.GetUtcNow();
        var settings = ProspectiveSettings.Parse(registration.ProtocolJson);
        var schedule = Schedule(registration);
        TradingCalendarIntegrity.Validate(registration.Calendar);
        ReferenceSourceIntegrity.RequireEligible(registration.Calendar.ReferenceSources, DateOnly.FromDateTime(settings.From.UtcDateTime),
            schedule[^1].Date, now, now);
        var bundle = registration.Bundle;
        var model = bundle.ModelSet.Models.Single();
        var expectedProtocol = new TechnicalTrendProtocol("Short", 5, [-.03, -.01, .01, .03]).Freeze();
        var artifact = MlModelArtifact.Create(NativeTechnicalPipeline.EngineId,
            MlContentIdentity.Compute(bundle.ModelSet.Horizons.Select(protocol => protocol.TargetId).ToArray()),
            TechnicalFeatureBuilder.SchemaId, model.CalibrationKnowledgeThrough, JsonSerializer.SerializeToUtf8Bytes(bundle));
        if (_ledger.ReadAll().Length != 0 || registration.RegisteredAt > now || registration.RegisteredAt < bundle.RecordedAt
            || now >= schedule[0].CloseUtc || registration.RegisteredAt <= settings.FitBoundary
            || registration.ProtocolCommit.Length != 40 || !registration.ProtocolCommit.All(Uri.IsHexDigit)
            || registration.Calendar.CalendarId != "US_EQUITY" || registration.ModelArtifactId != artifact.Id
            || model.Algorithm != TechnicalMlAlgorithm.LightGbm || model.Id != TechnicalTrendModel.ComputeId(model)
            || MlContentIdentity.Compute(model.Protocol.Freeze()) != MlContentIdentity.Compute(expectedProtocol)
            || bundle.ModelSet.Horizons.Length != 1 || MlContentIdentity.Compute(bundle.ModelSet.Horizons.Single().Freeze()) != MlContentIdentity.Compute(expectedProtocol)
            || bundle.PredictiveValidation != "NotEstablished" || bundle.Usage != "ResearchOnly"
            || bundle.Request.TemporalMode != "HistoricalReconstruction" || bundle.Request.Algorithm != TechnicalMlAlgorithm.LightGbm
            || bundle.Request.From != settings.From || bundle.Request.ValidationStart != settings.FitBoundary
            || bundle.Request.CalibrationStart != settings.FitBoundary.AddYears(-2)
            || bundle.Request.DataThrough > registration.RegisteredAt || bundle.RecordedAt > now
            || !bundle.TrainingInputs.Select(input => input.Series.Symbol).Order().SequenceEqual(settings.Symbols.Order())
            || !bundle.Request.Symbols.Order().SequenceEqual(settings.Symbols.Order())
            || model.TrainingKnowledgeThrough >= settings.FitBoundary.AddYears(-2) || model.CalibrationKnowledgeThrough >= settings.FitBoundary)
        {
            throw new InvalidDataException("Prospective registration requires the exact default candidate fitted before the first future decision.");
        }
        foreach (var input in bundle.TrainingInputs)
        {
            ValidateInput(input, bundle.RecordedAt, false);
        }
        // Fitting both references now checks purging/support and binds them to the frozen training inputs.
        Reference(registration);
        _ledger.Append("registration", settings.Id, ProspectiveJson.Encode(registration), () =>
        {
            if (_clock.GetUtcNow() >= schedule[0].CloseUtc)
            {
                throw new InvalidDataException("Registration became late before commit.");
            }
        });
    }

    public void Issue(NativeTechnicalPrediction[] predictions)
    {
        var now = _clock.GetUtcNow();
        var registration = Registration;
        var settings = ProspectiveSettings.Parse(registration.ProtocolJson);
        var schedule = Schedule(registration);
        if (predictions.Length != 16 || !predictions.Select(row => row.Request.Symbol).Order().SequenceEqual(settings.Symbols.Order()))
        {
            throw new InvalidDataException("One atomic complete sixteen-asset prospective panel is required.");
        }
        predictions = settings.Symbols.Select(symbol => predictions.Single(row => row.Request.Symbol == symbol)).ToArray();
        var session = predictions[0].Input.Series.Bars[^1].Session;
        var index = Array.FindIndex(schedule, day => day.Date == session);
        if (index < 0 || index >= settings.DecisionSessions)
        {
            throw new InvalidDataException("The decision is outside the fixed prospective schedule.");
        }
        ProspectiveRules.RequireIssueWindow(schedule[index], schedule[index + 1], now);
        var model = registration.Bundle.ModelSet.Models.Single();
        var reference = Reference(registration);
        var frequency = new List<double[]>();
        var momentum = new List<double[]>();
        foreach (var prediction in predictions)
        {
            var input = prediction.Input;
            var request = prediction.Request;
            ValidateInput(input, now, true);
            RequireFrozenSourceContract(input, registration);
            var frame = TechnicalFeatureBuilder.Build(input.Series)[^1];
            var expected = new TechnicalTrendAnalysisService(new TechnicalTrendPredictor()).Analyze(registration.Bundle.ModelSet, input.Series, frame.AsOf);
            if (prediction.RecordedAt > now || prediction.RecordedAt < registration.RegisteredAt
                || request.DecisionAt < registration.RegisteredAt || request.DecisionAt > prediction.RecordedAt
                || input.DecisionAt != request.DecisionAt || input.KnownThrough != request.DecisionAt
                || request.From != settings.From || request.ModelArtifactId != registration.ModelArtifactId
                || prediction.ModelArtifactId != registration.ModelArtifactId || prediction.ModelTrainingTemporalMode != "HistoricalReconstruction"
                || prediction.RequestId != request.RequestId || prediction.RequestSha256 != MlContentIdentity.Compute(request)
                || request.RequestId != RequestId(settings.Id, session, request.Symbol)
                || request.TemporalMode != "StrictObservedAsOf" || prediction.Usage != "ResearchOnly"
                || input.Series.Symbol != request.Symbol || input.Series.Bars[^1].Session != session
                || frame.AsOf < schedule[index].CloseUtc || frame.AsOf >= schedule[index + 1].OpenUtc
                || MlContentIdentity.Compute(frame) != MlContentIdentity.Compute(prediction.Features)
                || MlContentIdentity.Compute(expected) != MlContentIdentity.Compute(prediction.Forecast))
            {
                throw new InvalidDataException("Native issue identity, exact model, causal source or reproduced probabilities do not match.");
            }
            ProspectiveRules.RequireIssueWindow(schedule[index], schedule[index + 1], request.DecisionAt);
            ProspectiveRules.RequireIssueWindow(schedule[index], schedule[index + 1], prediction.RecordedAt);
            RequireScheduledPrefix(input, registration.Calendar, settings.From, session);
            var row = new TechnicalMlRow(request.Symbol, frame.AsOf, frame.Features, null, null, null);
            frequency.Add(model.AssetTrainingFrequencies.GetValueOrDefault(request.Symbol) ?? model.TrainingFrequencies);
            momentum.Add(reference.Predict(row));
        }
        var panel = new ProspectivePanel(session, now, predictions, frequency.ToArray(), momentum.ToArray());
        _ledger.Append("panel", session.ToString("yyyy-MM-dd"), ProspectiveJson.Encode(panel), () =>
            ProspectiveRules.RequireIssueWindow(schedule[index], schedule[index + 1], _clock.GetUtcNow()));
        var committedAt = _clock.GetUtcNow();
        // A second immutable receipt detects a commit that crossed the deadline (or an interrupted commit/receipt pair).
        _ledger.Append("receipt", session.ToString("yyyy-MM-dd"), ProspectiveJson.Encode(committedAt));
    }

    public void Settle(NativeTechnicalInput[] sources)
    {
        var now = _clock.GetUtcNow();
        var registration = Registration;
        var settings = ProspectiveSettings.Parse(registration.ProtocolJson);
        var schedule = Schedule(registration);
        if (sources.Length != 16 || !sources.Select(input => input.Series.Symbol).Order().SequenceEqual(settings.Symbols.Order()))
        {
            throw new InvalidDataException("Outcome collection requires a complete exact native panel.");
        }
        sources = settings.Symbols.Select(symbol => sources.Single(input => input.Series.Symbol == symbol)).ToArray();
        foreach (var source in sources)
        {
            ValidateInput(source, now, true);
            RequireFrozenSourceContract(source, registration);
        }
        var events = _ledger.ReadAll();
        foreach (var stored in events.Where(row => row.Kind == "panel" && !events.Any(other => other.Kind == "outcome" && other.Key == row.Key)))
        {
            var panel = ProspectiveJson.Decode<ProspectivePanel>(stored.Payload);
            var index = Array.FindIndex(schedule, day => day.Date == panel.Session);
            if (schedule[index + 5].CloseUtc > now || !HasTimelyReceipt(events, stored.Key, schedule[index + 1].OpenUtc!.Value))
            {
                continue;
            }
            var target = sources.Select((source, position) => ProspectiveRules.Target(panel.Predictions[position].Input.Series,
                source.Series, schedule.Skip(index).Take(6).ToArray(), now)!.Value).ToArray();
            var outcome = new ProspectiveOutcome(panel.Session, now, sources, target,
                target.Select(registration.Bundle.ModelSet.Models.Single().Protocol.Classify).ToArray());
            _ledger.Append("outcome", stored.Key, ProspectiveJson.Encode(outcome));
        }
    }

    public object Snapshot()
    {
        var registration = Registration;
        var settings = ProspectiveSettings.Parse(registration.ProtocolJson);
        var schedule = Schedule(registration);
        var events = _ledger.ReadAll();
        var now = _clock.GetUtcNow();
        return new
        {
            settings.Id, asOf = now, predictiveValidation = "NotEstablished", usage = "ResearchOnly",
            protocolSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(registration.ProtocolJson))), registration.ProtocolCommit,
            registration.ModelArtifactId, modelId = registration.Bundle.ModelSet.Models.Single().Id,
            registration.RegisteredAt, ledgerHead = events[^1].Sha256,
            schedule = schedule.Take(126).Select((day, index) => new
            {
                session = day.Date, decisionClose = day.CloseUtc, issueDeadline = schedule[index + 1].OpenUtc,
                labelClose = schedule[index + 5].CloseUtc,
                status = !events.Any(row => row.Kind == "panel" && row.Key == day.Date.ToString("yyyy-MM-dd"))
                    ? now >= schedule[index + 1].OpenUtc ? "Missed" : now < day.CloseUtc ? "Scheduled" : "AwaitingIssue"
                    : !HasTimelyReceipt(events, day.Date.ToString("yyyy-MM-dd"), schedule[index + 1].OpenUtc!.Value) ? "InvalidReceipt"
                    : events.Any(row => row.Kind == "outcome" && row.Key == day.Date.ToString("yyyy-MM-dd")) ? "MatureScored"
                    : now >= schedule[index + 5].CloseUtc ? "AwaitingOutcome" : "Immature"
            }).ToArray(),
            panels = events.Where(row => row.Kind == "panel").Select(row => ProspectiveJson.Decode<ProspectivePanel>(row.Payload)).ToArray(),
            outcomes = events.Where(row => row.Kind == "outcome").Select(row => ProspectiveJson.Decode<ProspectiveOutcome>(row.Payload)).ToArray()
        };
    }

    public static string RequestId(string campaignId, DateOnly session, string symbol) => $"{campaignId}-{session:yyyyMMdd}-{symbol}";

    private static bool HasTimelyReceipt(ProspectiveEvent[] events, string key, DateTimeOffset deadline) =>
        events.SingleOrDefault(row => row.Kind == "receipt" && row.Key == key) is { } receipt
        && ProspectiveJson.Decode<DateTimeOffset>(receipt.Payload) < deadline;

    private static MomentumReference Reference(ProspectiveRegistration registration)
    {
        var settings = ProspectiveSettings.Parse(registration.ProtocolJson);
        var protocol = registration.Bundle.ModelSet.Models.Single().Protocol;
        var rows = registration.Bundle.TrainingInputs.SelectMany(input => TechnicalMlDataset.Build(input.Series, protocol.ReturnProtocol)).ToArray();
        var split = TechnicalMlSplit.Create(rows, settings.FitBoundary.AddYears(-2), settings.FitBoundary,
            registration.Bundle.Request.DataThrough, registration.Bundle.Request.DataThrough);
        return MomentumReference.Fit(split.Train, protocol, settings.FitBoundary.AddYears(-2));
    }

    private static void ValidateInput(NativeTechnicalInput input, DateTimeOffset now, bool strict)
    {
        if (input.Sha256 != MlContentIdentity.Compute(input with { Sha256 = string.Empty })
            || input.CloseConvention != "ConsolidatedDaily" || input.Series.PriceConvention != "SplitAdjustedOHLCNoDividends"
            || input.Series.Currency != "USD" || input.Sources.Length != input.Series.Bars.Length
            || input.KnownThrough > now || input.DecisionAt > input.KnownThrough
            || strict && (input.TemporalMode != "StrictObservedAsOf" || input.KnownThrough != input.DecisionAt)
            || input.Sources.Any(row => row.Provider != "Alpaca" || row.Adjustment != "SplitAdjusted"
                || row.CloseConvention != "ConsolidatedDaily" || row.RecordedAtUtc > input.KnownThrough
                || row.AvailableAtUtc > input.DecisionAt || row.BarSize != "1d" || row.Symbol != input.Series.Symbol)
            || !input.Sources.Select(row => new TechnicalMlBar(DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime), row.AvailableAtUtc,
                row.Open, row.High, row.Low, row.Close, row.Volume, false)).SequenceEqual(input.Series.Bars))
        {
            throw new InvalidDataException("Native source identity, financial basis or observation availability is inconsistent.");
        }
        TechnicalFeatureBuilder.Build(input.Series);
    }

    private static void RequireFrozenSourceContract(NativeTechnicalInput input, ProspectiveRegistration registration)
    {
        var frozen = registration.Bundle.TrainingInputs.Single(value => value.Series.Symbol == input.Series.Symbol);
        if (input.CatalogId != frozen.CatalogId || input.CalendarSha256 != frozen.CalendarSha256
            || !input.CalendarVersionIds.SequenceEqual(frozen.CalendarVersionIds) || input.SelectionPolicy != frozen.SelectionPolicy)
        {
            throw new InvalidDataException("Catalog, reference calendar and source-selection policy must remain frozen throughout the campaign.");
        }
    }

    private static void RequireScheduledPrefix(NativeTechnicalInput input, TradingCalendarSnapshot calendar, DateTimeOffset from, DateOnly session)
    {
        var expected = calendar.Days.Where(day => day.CloseUtc is not null && day.CloseUtc >= from && day.Date <= session).OrderBy(day => day.Date).ToArray();
        if (!expected.Select(day => day.Date).SequenceEqual(input.Series.Bars.Select(bar => bar.Session))
            || input.Series.Bars.Where((bar, index) => bar.AvailableAt < expected[index].CloseUtc).Any())
        {
            throw new InvalidDataException("Strict native source does not cover the frozen session calendar exactly.");
        }
    }
}
