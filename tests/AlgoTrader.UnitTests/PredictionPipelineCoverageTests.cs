using AlgoTrader.Prediction;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class PredictionPipelineCoverageTests
{
    private static readonly DateTimeOffset AsOf = new(2025, 6, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void Embed_EmptyText_ReturnsZeroVector()
    {
        var embedding = SemanticEvidenceClustering.Embed("  \t  ", 64);

        Assert.That(embedding, Has.Length.EqualTo(64));
        Assert.That(embedding, Is.All.EqualTo(0));
    }

    [Test]
    public void Embed_NormalizesCaseAndWhitespaceAndProducesUnitLength()
    {
        var first = SemanticEvidenceClustering.Embed("Central   Bank raises Rates", 128);
        var second = SemanticEvidenceClustering.Embed(" central bank RAISES rates ", 128);

        Assert.That(first, Is.EqualTo(second));
        Assert.That(Math.Sqrt(first.Sum(value => value * value)), Is.EqualTo(1).Within(1e-12));
    }

    [TestCase(63)]
    [TestCase(2049)]
    public void Embed_InvalidDimensions_Throws(int dimensions)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SemanticEvidenceClustering.Embed("central bank", dimensions));
    }

    [Test]
    public void Cluster_GroupsMatchingDocumentsAndExcludesFutureEvidence()
    {
        var documents = new[]
        {
            Document("a", "Central bank raises interest rates", "publisher-a", AsOf.AddDays(-2)),
            Document("b", "Central bank raises interest rates", "publisher-b", AsOf.AddDays(-1)),
            Document("future", "Central bank raises interest rates", "publisher-c", AsOf.AddDays(1))
        };

        var clusters = SemanticEvidenceClustering.Cluster(documents, AsOf);

        Assert.That(clusters, Has.Length.EqualTo(1));
        Assert.That(clusters[0].DocumentIds, Is.EquivalentTo(new[] { "a", "b" }));
        Assert.That(clusters[0].IndependentPublishers, Is.EqualTo(2));
        Assert.That(clusters[0].Corroborated, Is.True);
        Assert.That(clusters[0].ContainsUnverifiedClaim, Is.True);
    }

    [Test]
    public void Cluster_InvalidOptions_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SemanticEvidenceClustering.Cluster(
                Array.Empty<ResearchDocument>(),
                AsOf,
                new SemanticEvidenceOptions(SimilarityThreshold: 0.1)));
    }

    [Test]
    public void Extract_FitsVocabularyFromAvailableDocumentsAndEmitsStructuredClaims()
    {
        var first = Document("a", "Central bank signals inflation pressure", "publisher-a", AsOf.AddDays(-2)) with
        {
            Claims = new[] { new EvidenceClaim("inflation", "up", "inflation pressure", "confirmed") }
        };
        var second = Document("b", "Central bank signals inflation pressure", "publisher-b", AsOf.AddDays(-1));
        var third = Document("c", "European markets face pressure", "publisher-c", AsOf.AddDays(-1));
        var future = Document("future", "Central bank signals inflation pressure", "publisher-future", AsOf.AddDays(2));
        var metadata = Document("metadata", "Central bank signals inflation pressure", "publisher-d", AsOf.AddDays(-1)) with
        {
            Kind = "gdelt-metadata"
        };

        var signals = ResearchSignalExtractor.Extract(
            new[] { first, second, third, future, metadata },
            AsOf,
            new SignalVocabulary(MinimumDocuments: 2, MaximumFeatures: 16));

        Assert.That(signals, Is.Not.Empty);
        Assert.That(signals.All(signal => signal.DocumentId != "future" && signal.DocumentId != "metadata"), Is.True);
        Assert.That(signals.Any(signal => signal.Feature == "claim:inflation:up" && signal.Status == "confirmed"), Is.True);
        Assert.That(signals.All(signal => signal.AvailableAt <= AsOf), Is.True);
    }

    [Test]
    public void Extract_InvalidVocabularySettings_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ResearchSignalExtractor.Extract(
                Array.Empty<ResearchDocument>(),
                AsOf,
                new SignalVocabulary(MinimumDocuments: 0)));
    }

    [Test]
    public void Validate_RejectsInvalidClaimAndTemporallyInconsistentDocument()
    {
        var invalidClaim = Document("a", "Rates are rising", "publisher-a", AsOf) with
        {
            Claims = new[] { new EvidenceClaim("rates", "up", "text not present", "reported") }
        };
        var invalidDates = Document("b", "Rates are rising", "publisher-b", AsOf) with
        {
            FirstSeenAt = AsOf.AddTicks(-1)
        };

        Assert.Throws<ArgumentException>(() => ResearchSignalExtractor.Validate(new[] { invalidClaim }));
        Assert.Throws<ArgumentException>(() => ResearchSignalExtractor.Validate(new[] { invalidDates }));
    }

    [Test]
    public void BuildPointInTimeDecisions_AcceptsEvidenceKnownByDecisionTime()
    {
        var decision = Decision("decision", "risk", AsOf.AddDays(-1), AsOf, new[] { 0.75 });
        var signal = Signal("risk", 0.75, AsOf.AddDays(-2), AsOf.AddDays(-3));

        var result = HistoricalValidation.BuildPointInTimeDecisions(new[] { decision }, new[] { signal });

        Assert.That(result, Is.EqualTo(new[] { decision }));
    }

    [Test]
    public void BuildPointInTimeDecisions_RejectsMalformedDecisionSchemaAndOutcomeTiming()
    {
        var noFeatures = Decision("empty", "risk", AsOf.AddDays(-1), AsOf, Array.Empty<double>());
        var mismatch = Decision("mismatch", "risk", AsOf.AddDays(-1), AsOf, new[] { 1.0, 2.0 });
        var futureOutcome = Decision("future", "risk", AsOf, AsOf.AddDays(-1), new[] { 1.0 });

        Assert.Throws<ArgumentException>(() => HistoricalValidation.BuildPointInTimeDecisions(new[] { noFeatures }, Array.Empty<HistoricalSignal>()));
        Assert.Throws<ArgumentException>(() => HistoricalValidation.BuildPointInTimeDecisions(new[] { mismatch }, Array.Empty<HistoricalSignal>()));
        Assert.Throws<ArgumentException>(() => HistoricalValidation.BuildPointInTimeDecisions(new[] { futureOutcome }, Array.Empty<HistoricalSignal>()));
    }

    [Test]
    public void BuildPointInTimeDecisions_RejectsNonFiniteFeaturesAndMissingCaseEvidence()
    {
        var nonFinite = Decision("non-finite", "risk", AsOf.AddDays(-1), AsOf, new[] { double.NaN });
        var noEvidence = Decision("missing", "risk", AsOf.AddDays(-1), AsOf, new[] { 1.0 });

        Assert.Throws<ArgumentException>(() =>
            HistoricalValidation.BuildPointInTimeDecisions(
                new[] { nonFinite },
                new[] { Signal("risk", double.NaN, AsOf.AddDays(-2), AsOf.AddDays(-2)) }));
        Assert.Throws<InvalidOperationException>(() =>
            HistoricalValidation.BuildPointInTimeDecisions(
                new[] { noEvidence },
                Array.Empty<HistoricalSignal>()));
    }

    [TestCase("http://example.org/source", -2, -3, 1.0)]
    [TestCase("https://example.org/source", 0, -3, 1.0)]
    [TestCase("https://example.org/source", -2, 1, 1.0)]
    [TestCase("https://example.org/source", -2, -3, 2.0)]
    public void BuildPointInTimeDecisions_RejectsFutureOrInsecureOrMismatchedEvidence(
        string url,
        int availableOffset,
        int publishedOffset,
        double value)
    {
        var decision = Decision("decision", "risk", AsOf.AddDays(-1), AsOf, new[] { 1.0 });
        var signal = new HistoricalSignal(
            "signal",
            decision.CaseId,
            AsOf.AddDays(availableOffset),
            "risk",
            value,
            url,
            AsOf.AddDays(publishedOffset));

        Assert.Throws<InvalidOperationException>(() =>
            HistoricalValidation.BuildPointInTimeDecisions(new[] { decision }, new[] { signal }));
    }

    [Test]
    public void HistoricalValidationRun_ReportsNoFoldWhenMaturedTrainingHistoryIsInsufficient()
    {
        var decision = Decision("decision", "risk", AsOf.AddDays(-1), AsOf, new[] { 0.75 });
        var signal = Signal("risk", 0.75, AsOf.AddDays(-2), AsOf.AddDays(-3));

        var result = HistoricalValidation.Run(
            "policy",
            new[] { decision },
            new[] { signal },
            Array.Empty<HistoricalPrice>());

        Assert.That(result.TotalDecisions, Is.EqualTo(1));
        Assert.That(result.Instruments, Is.Zero);
        Assert.That(result.Folds, Is.Empty);
        Assert.That(result.Warnings.Any(warning => warning.Contains("No market prices", StringComparison.Ordinal)), Is.True);
        Assert.That(result.Warnings.Any(warning => warning.Contains("No eligible out-of-sample folds", StringComparison.Ordinal)), Is.True);
    }

    [Test]
    public void HistoricalValidationRun_TrainsMaturedFoldsAndSimulatesTheTradingProxy()
    {
        var firstAsOf = AsOf.AddDays(-200);
        var decisions = Enumerable.Range(0, 120)
            .Select(index =>
            {
                var asOf = firstAsOf.AddDays(index);
                return new HistoricalDecision(
                    "decision-" + index,
                    "case-" + index,
                    "policy",
                    asOf,
                    asOf.AddDays(1),
                    index % 2 == 0,
                    index % 2 == 0 ? 0.02 : -0.01,
                    new[] { "risk" },
                    new[] { index % 2 == 0 ? 1.0 : -1.0 });
            })
            .ToArray();
        var signals = decisions.Select(decision => new HistoricalSignal(
            "signal-" + decision.Id,
            decision.CaseId,
            decision.AsOf,
            "risk",
            decision.Features[0],
            "https://example.org/evidence",
            decision.AsOf)).ToArray();
        var prices = Enumerable.Range(0, 180)
            .Select(index => new HistoricalPrice("AAA", firstAsOf.AddDays(index), 100 + index * 0.1))
            .ToArray();

        var report = HistoricalValidation.Run(
            "policy",
            decisions,
            signals,
            prices,
            new HistoricalValidationOptions(
                MinTraining: 30,
                EmbargoDays: 0,
                TransactionCostBps: 5,
                PositionThreshold: 0.5,
                EvaluationDays: 14));

        Assert.That(report.Folds, Is.Not.Empty);
        Assert.That(report.Folds.All(fold =>
            fold.TrainingCount >= 30 &&
            fold.TestCount > 0 &&
            fold.ModelStatus is "experimental" or "insufficient-evidence"), Is.True);
        Assert.That(report.Folds.Any(fold => fold.Trades > 0), Is.True);
        Assert.That(report.Warnings.Any(warning => warning.Contains("Trading proxy", StringComparison.Ordinal)), Is.True);
    }

    [Test]
    public void HistoricalValidationRun_RejectsDuplicateDecisionIdentifiers()
    {
        var first = Decision("same", "risk", AsOf.AddDays(-2), AsOf.AddDays(-1), new[] { 0.5 });
        var second = first with { AsOf = first.AsOf.AddTicks(1), OutcomeKnownAt = AsOf };
        var signals = new[]
        {
            Signal("risk", 0.5, AsOf.AddDays(-3), AsOf.AddDays(-3)) with { CaseId = first.CaseId },
            Signal("risk", 0.5, AsOf.AddDays(-3), AsOf.AddDays(-3)) with { CaseId = second.CaseId }
        };

        Assert.Throws<ArgumentException>(() =>
            HistoricalValidation.Run("policy", new[] { first, second }, signals, Array.Empty<HistoricalPrice>()));
    }

    [Test]
    public void HistoricalValidationRun_RejectsAnEmptyCategoryAndInvalidPriceData()
    {
        var decision = Decision("decision", "risk", AsOf.AddDays(-1), AsOf, new[] { 0.75 });
        var signal = Signal("risk", 0.75, AsOf.AddDays(-2), AsOf.AddDays(-3));
        var emptyCategory = decision with { Category = "other" };

        Assert.Throws<InvalidOperationException>(() =>
            HistoricalValidation.Run("policy", new[] { emptyCategory }, new[] { signal }, Array.Empty<HistoricalPrice>()));

        var duplicatePrices = new[]
        {
            new HistoricalPrice("AAA", AsOf, 100),
            new HistoricalPrice("AAA", AsOf, 101)
        };
        Assert.Throws<ArgumentException>(() =>
            HistoricalValidation.Run("policy", new[] { decision }, new[] { signal }, duplicatePrices));
    }

    [Test]
    public void Analyze_ComputesExposedAndControlRatesForAvailablePrecursorEvidence()
    {
        var observations = Enumerable.Range(0, 70)
            .Select(index => new MarketObservation("AAA", AsOf.AddDays(index - 69), 100 + index))
            .ToArray();
        var publishedAt = AsOf.AddDays(-20);
        var evidence = new[]
        {
            new DiscoveryEvidenceObservation(
                "alert",
                publishedAt,
                publishedAt,
                "https://example.org/alert",
                "policy-alert",
                1)
        };

        var report = UnsupervisedMarketDiscovery.Analyze(
            observations,
            evidence,
            AsOf,
            new DiscoverySettings(
                Lookback: 30,
                MinHistory: 20,
                PrecursorDays: 10,
                ForecastDays: 1,
                EmbargoDays: 0,
                MinimumExposure: 1));

        var association = report.Associations.Single(item => item.Feature == "policy-alert");
        Assert.That(association.ExposedWindows, Is.GreaterThan(0));
        Assert.That(association.UnexposedWindows, Is.GreaterThan(0));
        Assert.That(association.ExposedShocks, Is.Zero);
        Assert.That(association.UnexposedShocks, Is.Zero);
        Assert.That(association.SmoothedRiskRatio, Is.GreaterThan(0));
    }

    [Test]
    public void Analyze_RejectsEmptyOrInvalidMarketInput()
    {
        Assert.Throws<InvalidOperationException>(() =>
            UnsupervisedMarketDiscovery.Analyze(
                Array.Empty<MarketObservation>(),
                Array.Empty<DiscoveryEvidenceObservation>(),
                AsOf));
        Assert.Throws<ArgumentException>(() =>
            UnsupervisedMarketDiscovery.Analyze(
                new[] { new MarketObservation("AAA", AsOf, 0) },
                Array.Empty<DiscoveryEvidenceObservation>(),
                AsOf));
    }

    [Test]
    public void Analyze_FiltersFutureBarsAndReturnsStableNoShockReportForSmoothPrices()
    {
        var observations = Enumerable.Range(0, 70)
            .Select(index => new MarketObservation("AAA", AsOf.AddDays(index - 69), 100 + index))
            .Append(new MarketObservation("FUTURE", AsOf.AddDays(1), 100))
            .ToArray();

        var report = UnsupervisedMarketDiscovery.Analyze(
            observations,
            Array.Empty<DiscoveryEvidenceObservation>(),
            AsOf,
            new DiscoverySettings(Lookback: 30, MinHistory: 20));

        Assert.That(report.Assets, Is.EqualTo(1));
        Assert.That(report.Shocks, Is.Empty);
        Assert.That(report.EligibleDays, Is.GreaterThan(0));
        Assert.That(report.Warnings.Any(warning => warning.Contains("Few discovered shocks", StringComparison.Ordinal)), Is.True);
    }

    [Test]
    public void Analyze_RejectsInvalidEvidenceAndDuplicateAssetTimestamps()
    {
        var bars = Enumerable.Range(0, 50)
            .Select(index => new MarketObservation("AAA", AsOf.AddDays(index - 49), 100 + index))
            .ToArray();
        var duplicateBar = bars.Append(bars[^1]).ToArray();
        var invalidEvidence = new[]
        {
            new DiscoveryEvidenceObservation("e", AsOf, AsOf.AddTicks(-1), "https://example.org", "rates", 1)
        };

        Assert.Throws<ArgumentException>(() =>
            UnsupervisedMarketDiscovery.Analyze(
                duplicateBar,
                Array.Empty<DiscoveryEvidenceObservation>(),
                AsOf,
                new DiscoverySettings(Lookback: 30, MinHistory: 20)));
        Assert.Throws<ArgumentException>(() =>
            UnsupervisedMarketDiscovery.Analyze(
                bars,
                invalidEvidence,
                AsOf,
                new DiscoverySettings(Lookback: 30, MinHistory: 20)));
    }

    [Test]
    public void DiscoveryLearningRun_WithInsufficientPricesReturnsAllFeatureComparisonsWithoutFittingModels()
    {
        var observations = Enumerable.Range(0, 12)
            .Select(index => new MarketObservation("AAA", AsOf.AddDays(index - 11), 100 + index))
            .ToArray();

        var result = DiscoveryLearningPipeline.Run(
            observations,
            Array.Empty<ResearchDocument>(),
            AsOf);

        Assert.That(result.PhaseB, Is.Empty);
        Assert.That(result.Validation.TrainedModels, Is.Zero);
        Assert.That(result.Comparisons, Has.Length.EqualTo(Enum.GetValues<FeatureSet>().Length));
        Assert.That(result.Validation.Warnings.Any(warning => warning.Contains("no model promotion", StringComparison.OrdinalIgnoreCase)), Is.True);
    }

    [Test]
    public void DiscoveryLearningRun_FitsWalkForwardModelsOnMaturedSyntheticObservations()
    {
        var observations = new List<MarketObservation>();
        double price = 100;
        for (int index = 0; index < 300; index++)
        {
            if (index > 0)
            {
                var dailyReturn = index % 10 == 0 ? -0.10 : 0.001;
                price *= Math.Exp(dailyReturn);
            }

            observations.Add(new MarketObservation("AAA", AsOf.AddDays(index - 299), price));
        }

        var documents = new[]
        {
            Document("a", "Inflation pressure increases", "publisher-a", AsOf.AddDays(-290)),
            Document("b", "Inflation pressure persists", "publisher-b", AsOf.AddDays(-280)),
            Document("c", "Inflation pressure spreads", "publisher-c", AsOf.AddDays(-270)),
            Document("d", "Earnings outlook improves", "publisher-d", AsOf.AddDays(-260))
        };
        var settings = new LearningSettings(
            PrecursorDays: 30,
            ForecastDays: 3,
            StepDays: 20,
            MinimumTrainingRows: 30,
            EmbargoDays: 0,
            MinimumDocumentFrequency: 3,
            MaximumFeatures: 8,
            MinimumTestRows: 5,
            ShockThreshold: 4,
            Lookback: 30,
            MinHistory: 20);

        var report = DiscoveryLearningPipeline.Run(observations, documents, AsOf, settings);

        Assert.That(report.PhaseB, Is.Not.Empty);
        Assert.That(report.Validation.TrainedModels, Is.GreaterThan(0));
        Assert.That(report.Comparisons, Has.Length.EqualTo(Enum.GetValues<FeatureSet>().Length));
        Assert.That(report.Comparisons!.All(comparison => comparison.Validation.Count > 0), Is.True);
        Assert.That(report.PhaseB.All(point =>
            point.Probability is >= 0 and <= 1 &&
            point.AsOf <= AsOf &&
            point.ModelCutoff <= point.AsOf), Is.True);
    }

    [Test]
    public void DiscoveryLearningRun_RejectsInvalidSettingsAndMissingMarketHistory()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DiscoveryLearningPipeline.Run(
                new[] { new MarketObservation("AAA", AsOf, 100) },
                Array.Empty<ResearchDocument>(),
                AsOf,
                new LearningSettings(MaxAssets: 0)));
        Assert.Throws<InvalidOperationException>(() =>
            DiscoveryLearningPipeline.Run(
                Array.Empty<MarketObservation>(),
                Array.Empty<ResearchDocument>(),
                AsOf));
    }

    private static ResearchDocument Document(string id, string text, string publisher, DateTimeOffset at) =>
        new(id, "https://example.org/" + id, at, at, text, publisher);

    private static HistoricalDecision Decision(
        string id,
        string feature,
        DateTimeOffset asOf,
        DateTimeOffset outcomeKnownAt,
        double[] features) =>
        new(id, "case-1", "policy", asOf, outcomeKnownAt, true, 0.01, features.Length == 0 ? Array.Empty<string>() : new[] { feature }, features);

    private static HistoricalSignal Signal(string feature, double value, DateTimeOffset availableAt, DateTimeOffset publishedAt) =>
        new("signal", "case-1", availableAt, feature, value, "https://example.org/evidence", publishedAt);
}
