using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public static class StaticForwardProjectionCampaign
{
    public static async Task<int> FitAsync(string requestPath, string outputPath, CancellationToken cancellationToken = default)
    {
        var request = await ReadAsync<StaticForwardFitRequest>(requestPath, cancellationToken);
        var model = StaticForwardTableFitter.Fit(request.Observations, request.KnowledgeLimits,
            request.TrainingAsOf, request.Options, request.ValidationEvidence);
        await WriteNewAsync(outputPath, model, cancellationToken);
        Console.WriteLine($"StaticForwardTableFitted: {model.Id}; observations={model.Global.Count}; feature={model.Options.Feature}");
        return 0;
    }

    public static async Task<int> ProjectAsync(string requestPath, string modelPath, string outputPath,
        CancellationToken cancellationToken = default)
    {
        var request = await ReadAsync<StaticForwardRequest>(requestPath, cancellationToken);
        var model = await ReadAsync<StaticForwardModel>(modelPath, cancellationToken);
        var projection = StaticForwardProjector.Project(model, request);
        await WriteNewAsync(outputPath, new
        {
            Forecast = projection,
            PredictiveValidation = "NotEstablished",
            DispersionMeaning = "Mean plus/minus one historical normalized standard deviation; not a calibrated coverage interval"
        }, cancellationToken);
        Console.WriteLine($"StaticForwardProjectionExecuted: {projection.DecisionStatus}; model={model.Id}");
        return 0;
    }

    private static async Task<T> ReadAsync<T>(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<T>(stream, Options(), cancellationToken)
            ?? throw new ArgumentException("A complete JSON request or artifact is required.");
    }

    private static async Task WriteNewAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        await JsonSerializer.SerializeAsync(stream, value, Options(), cancellationToken);
    }

    private static JsonSerializerOptions Options() => new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
}
