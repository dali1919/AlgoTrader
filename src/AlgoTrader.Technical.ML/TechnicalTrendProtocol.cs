using System.Text.Json.Serialization;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendProtocol(string Name, int HorizonSessions, double[] Boundaries,
    string TargetKind = "AbsoluteNetReturn", string? BenchmarkSymbol = null, double RoundTripCostBps = 20,
    double BenchmarkCostBps = 0, string Currency = "USD", int Seed = 1919, int MinimumClassSupport = 10,
    string[]? Classes = null, string[]? Features = null, TechnicalTrendTrainingOptions? Training = null,
    TechnicalTrendCalibrationOptions? Calibration = null, string BoundaryRule = "UpperInclusive",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TechnicalTrendSelectionOptions? Selection = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TechnicalTrendSupportOptions? Support = null)
{
    public static IReadOnlyList<string> DefaultClassNames
    {
        get;
    } = Array.AsReadOnly(new[]
    {
        "StrongBearish", "Bearish", "Neutral", "Bullish", "StrongBullish"
    });

    [JsonIgnore]
    public IReadOnlyList<string> ClassNames => Classes ?? DefaultClassNames;
    [JsonIgnore]
    public IReadOnlyList<string> SelectedFeatures => Features ?? TechnicalMlDataset.FeatureNames;
    [JsonIgnore]
    public TechnicalTrendTrainingOptions TrainingOptions => Training ?? new();
    [JsonIgnore]
    public TechnicalTrendCalibrationOptions CalibrationOptions => Calibration ?? new();

    [JsonIgnore]
    public TechnicalMlProtocol ReturnProtocol => new(HorizonSessions, 0, RoundTripCostBps, Seed,
        TargetKind, BenchmarkSymbol, BenchmarkCostBps, Currency);

    [JsonIgnore]
    public string TargetId => MlContentIdentity.Compute(new
    {
        Kind = "OrderedReturnClasses-v1",
        ReturnTarget = ReturnProtocol.TargetId,
        Boundaries,
        BoundaryRule,
        Classes = ClassNames
    });

    public static TechnicalTrendProtocol[] Defaults() =>
    [
        new("Short", 5, [-.03, -.01, .01, .03]),
        new("Medium", 63, [-.15, -.05, .05, .15]),
        new("Long", 252, [-.30, -.10, .10, .30])
    ];

    public void Validate()
    {
        ReturnProtocol.Validate();
        TrainingOptions.Validate();
        CalibrationOptions.Validate();
        Selection?.Validate();
        Support?.Validate();
        if (Selection?.Enabled == true && CalibrationOptions.Enabled
            && (CalibrationOptions.MinimumInverseTemperature > 1 || CalibrationOptions.MaximumInverseTemperature < 1))
        {
            throw new ArgumentException("Probability selection requires calibration bounds containing the raw identity transform.");
        }
        if (string.IsNullOrWhiteSpace(Name) || Name.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-')
            || BoundaryRule is not ("UpperInclusive" or "LowerInclusive")
            || MinimumClassSupport < 1 || ClassNames.Count < 2 || Support?.MinimumObservedClasses > ClassNames.Count || ClassNames.Any(string.IsNullOrWhiteSpace)
            || ClassNames.Distinct(StringComparer.Ordinal).Count() != ClassNames.Count
            || SelectedFeatures.Count == 0 || SelectedFeatures.Distinct(StringComparer.Ordinal).Count() != SelectedFeatures.Count
            || SelectedFeatures.Any(feature => !TechnicalMlDataset.FeatureNames.Contains(feature, StringComparer.Ordinal))
            || Boundaries is null || Boundaries.Length != ClassNames.Count - 1 || Boundaries.Any(value => !double.IsFinite(value))
            || Boundaries.Zip(Boundaries.Skip(1)).Any(pair => pair.First >= pair.Second)
            || TargetKind == "AbsoluteNetReturn" && Boundaries[0] <= -1)
        {
            throw new ArgumentException("A safe horizon name, unique classes/features, matching ordered finite boundaries and positive class support are required.");
        }
    }

    public int Classify(double targetReturn)
    {
        Validate();
        return ClassifyValidated(targetReturn);
    }

    // Fitting loops validate the immutable protocol once before processing rows.
    internal int ClassifyValidated(double targetReturn)
    {
        if (!double.IsFinite(targetReturn))
        {
            throw new ArgumentException("A finite target return is required.");
        }
        for (var i = 0; i < Boundaries.Length; i++)
        {
            if (targetReturn < Boundaries[i] || BoundaryRule == "UpperInclusive" && targetReturn == Boundaries[i])
            {
                return i;
            }
        }
        return Boundaries.Length;
    }

    internal static TechnicalTrendProtocol[] ValidateHorizons(TechnicalTrendProtocol[] protocols)
    {
        if (protocols is null || protocols.Length == 0 || protocols.Any(protocol => protocol is null)
            || protocols.Select(protocol => protocol.Name).Distinct(StringComparer.Ordinal).Count() != protocols.Length
            || protocols.Select(protocol => protocol.HorizonSessions).Distinct().Count() != protocols.Length)
        {
            throw new ArgumentException("A nonempty set of distinct named horizons is required.");
        }
        foreach (var protocol in protocols)
        {
            protocol.Validate();
        }
        var result = protocols.OrderBy(protocol => protocol.HorizonSessions).ToArray();
        var reference = result[0];
        if (result.Any(protocol => protocol.Currency != reference.Currency))
        {
            throw new ArgumentException("A common source currency is required within a forecast bundle.");
        }
        return result;
    }

    internal float[] SelectFeatures(float[] values) => TechnicalMlDataset.FeatureNames.Select((name, index) =>
        SelectedFeatures.Contains(name, StringComparer.Ordinal) ? values[index] : 0f).ToArray();

    public TechnicalTrendProtocol Freeze() => this with
    {
        Boundaries = Boundaries.ToArray(),
        Classes = ClassNames.ToArray(),
        Features = SelectedFeatures.ToArray(),
        Training = TrainingOptions,
        Calibration = CalibrationOptions
    };
}


