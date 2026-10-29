using System.Text.Json;

namespace NativeProspective;

public sealed record ProspectiveSettings(string Id, DateOnly FirstSession, int DecisionSessions,
    DateTimeOffset FitBoundary, DateTimeOffset From, string[] Symbols, int HorizonSessions, int CalibrationYears)
{
    public static ProspectiveSettings Parse(string json)
    {
        var settings = JsonSerializer.Deserialize<ProspectiveSettings>(json, ProspectiveJson.Options)
            ?? throw new InvalidDataException("Missing prospective protocol.");
        if (settings.Id != "native-lightgbm-short-prospective-v1" || settings.DecisionSessions != 126
            || settings.HorizonSessions != 5 || settings.CalibrationYears != 2 || settings.From >= settings.FitBoundary
            || settings.FitBoundary.Offset != TimeSpan.Zero || settings.From.Offset != TimeSpan.Zero
            || settings.Symbols.Length != 16 || settings.Symbols.Distinct().Count() != 16
            || !settings.Symbols.Order().SequenceEqual(new[] { "ORCL", "CSCO", "COP", "SLB", "MRK", "AMGN", "CL", "KMB", "DE", "MCD", "TJX", "D", "ECL", "SHW", "VZ", "T" }.Order()))
        {
            throw new InvalidDataException("The registered Short LightGbm protocol and exact sixteen-asset panel are required.");
        }
        return settings;
    }
}
