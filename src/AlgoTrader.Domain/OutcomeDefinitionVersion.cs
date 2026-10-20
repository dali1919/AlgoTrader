namespace AlgoTrader.Domain;

using System.Text.Json.Serialization;

// The legacy count field retains its wire name; null unit means calendar days.
[method: JsonConstructor]
public sealed record OutcomeDefinitionVersion(string Id, int HorizonDays, string Definition,
    string? HorizonUnit = null)
{
    private readonly string? _horizonUnit = ValidateUnit(HorizonUnit);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HorizonUnit
    {
        get => _horizonUnit;
        init => _horizonUnit = ValidateUnit(value);
    }

    public OutcomeDefinitionVersion(string id, int horizonDays, string definition) : this(id, horizonDays, definition, null)
    {
    }

    private static string? ValidateUnit(string? unit)
    {
        return unit is null or "TradingSessions" ? unit : throw new ArgumentException("Unsupported outcome horizon unit.");
    }
}
