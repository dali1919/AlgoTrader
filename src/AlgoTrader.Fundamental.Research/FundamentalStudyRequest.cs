using System.Text.Json.Serialization;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.Fundamental.Research;

public sealed record FundamentalStudyRequest(string DatasetVersion, string PriceSeriesPath, string SourceDirectory,
    string Profile, string[] DevelopmentSymbols, string[] ExternalSymbols, TechnicalTrendProtocol[] Horizons,
    FundamentalStudyFold[] Folds, DateTimeOffset EvaluationCutoff,
    FundamentalKnowledgeMode KnowledgeMode = FundamentalKnowledgeMode.HistoricalReconstruction,
    string[]? FundamentalFeatures = null, double[]? L2Grid = null, int[]? HistoryYears = null,
    double[]? TechnicalWeights = null, int InnerValidationYears = 2,
    int MinimumClassSupport = 10, int MinimumCalibrationRows = 120, int MinimumCalibrationDates = 60,
    int MinimumWeightRows = 60, int MinimumWeightDates = 40, int MaximumFeatureAgeDays = 100,
    double MinimumFeatureCoverage = 0.66, LearnedEnsembleOptions? LearnedFusion = null,
    Dictionary<string, string>? CorporateCiks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ObservationStart = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ProducerCalibrationMonths = null)
{
    public void Validate()
    {
        LearnedFusion?.Validate();
        if (ProducerCalibrationMonths is < 1 or > 36 || string.IsNullOrWhiteSpace(DatasetVersion)
            || Profile is not ("Macro" or "Corporate" or CorporateFeatureProfiles.Eight)
            || DevelopmentSymbols is null || DevelopmentSymbols.Length == 0 || ExternalSymbols is null
            || DevelopmentSymbols.Concat(ExternalSymbols).Any(string.IsNullOrWhiteSpace)
            || DevelopmentSymbols.Concat(ExternalSymbols).Distinct().Count() != DevelopmentSymbols.Length + ExternalSymbols.Length
            || Horizons is null || Horizons.Length == 0 || Horizons.Select(horizon => horizon.TargetId).Distinct().Count() != Horizons.Length
            || Folds is null || Folds.Length == 0 || Folds.Select(fold => fold.Id).Distinct().Count() != Folds.Length
            || Folds.Any(fold => string.IsNullOrWhiteSpace(fold.Id) || fold.Id.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-')
                || fold.CalibrationStart >= fold.WeightSelectionStart || fold.WeightSelectionStart >= fold.TestStart
                || fold.TestStart >= fold.TestEnd || fold.TestEnd > EvaluationCutoff)
            || InnerValidationYears < 1 || MaximumFeatureAgeDays < 1 || MinimumClassSupport < 1
            || !double.IsFinite(MinimumFeatureCoverage) || MinimumFeatureCoverage is <= 0 or > 1
            || MinimumCalibrationRows < 2 || MinimumCalibrationDates < 2 || MinimumWeightRows < 2 || MinimumWeightDates < 2
            || !Enum.IsDefined(KnowledgeMode)
            || (L2Grid ?? [0.01, 0.1, 1]).Any(value => !double.IsFinite(value) || value <= 0)
            || (L2Grid ?? [0.01, 0.1, 1]).Length == 0
            || (HistoryYears ?? [5, 0]).Any(value => value < 0) || (HistoryYears ?? [5, 0]).Length == 0
            || (TechnicalWeights ?? [0, 0.25, 0.5, 0.75, 1]).Any(value => !double.IsFinite(value) || value is < 0 or > 1))
        {
            throw new ArgumentException("Explicit compatible universes, bounded grids and ordered purged research phases are required.");
        }
        if (ObservationStart.HasValue && ObservationStart.Value >= Folds.Min(fold => fold.CalibrationStart))
        {
            throw new ArgumentException("The declared observation start must allow fitting before every calibration partition.");
        }
        foreach (var horizon in Horizons)
        {
            horizon.Validate();
        }
        if (Profile == CorporateFeatureProfiles.Eight && FundamentalFeatures is not null)
        {
            throw new ArgumentException("P8 requires its complete canonical eight-factor schema; subsets use a different contract.");
        }
        if (Profile is "Corporate" or CorporateFeatureProfiles.Eight)
        {
            CorporateIssuerRegistry.Validate(DevelopmentSymbols.Concat(ExternalSymbols), CorporateCiks);
        }
        var ordered = Folds.OrderBy(fold => fold.TestStart).ToArray();
        if (ordered.Zip(ordered.Skip(1)).Any(pair => pair.First.TestEnd > pair.Second.TestStart))
        {
            throw new ArgumentException("Outer test folds must not overlap.");
        }
    }
}
