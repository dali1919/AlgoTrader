using System.Text.Json.Serialization;

namespace AlgoTrader.Fundamental.Research;

public sealed record FundamentalStudyFold(string Id, DateTimeOffset CalibrationStart,
    DateTimeOffset WeightSelectionStart, DateTimeOffset TestStart, DateTimeOffset TestEnd,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsOofHistoryOnly = false);
