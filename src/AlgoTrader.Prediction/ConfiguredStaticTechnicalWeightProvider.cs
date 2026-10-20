namespace AlgoTrader.Prediction;

public sealed class ConfiguredStaticTechnicalWeightProvider : IStaticTechnicalWeightProvider
{
    private readonly string _configurationJson;

    public ConfiguredStaticTechnicalWeightProvider(StaticTechnicalConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        StaticTechnicalWeightSnapshot.Validate(configuration);
        _configurationJson = System.Text.Json.JsonSerializer.Serialize(configuration);
    }

    public StaticTechnicalWeightSnapshot GetSnapshot(StaticTechnicalContext context)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<StaticTechnicalConfiguration>(_configurationJson)
            ?? throw new InvalidOperationException("Configuration could not be restored.");
        return new(copy.Version, copy.AvailableAt, copy, context.Regime);
    }
}
