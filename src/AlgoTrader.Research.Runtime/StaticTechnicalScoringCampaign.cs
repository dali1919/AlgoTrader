using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoTrader.Prediction;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.HostV6;

public static class StaticTechnicalScoringCampaign
{
    public static async Task<int> WriteDefaultConfigurationAsync(string outputPath, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            4096, useAsync: true);
        await JsonSerializer.SerializeAsync(stream, new StaticTechnicalConfiguration(),
            new JsonSerializerOptions { WriteIndented = true }, cancellationToken);
        return 0;
    }

    public static async Task<int> RunAsync(string requestPath, string configurationPath, string outputPath,
        CancellationToken cancellationToken = default)
    {
        var json = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var requestBytes = await File.ReadAllBytesAsync(requestPath, cancellationToken);
        var configurationBytes = await File.ReadAllBytesAsync(configurationPath, cancellationToken);
        var request = JsonSerializer.Deserialize<StaticTechnicalScoringRequest>(requestBytes, json)
            ?? throw new ArgumentException("A scoring request is required.");
        var configuration = JsonSerializer.Deserialize<StaticTechnicalConfiguration>(configurationBytes, json)
            ?? throw new ArgumentException("A scoring configuration is required.");
        // All coefficients come from the supplied configuration; no file is overwritten and no model is trained.
        var services = new ServiceCollection().AddStaticTechnicalScoring(configuration);
        using var provider = services.BuildServiceProvider();
        var result = provider.GetRequiredService<StaticTechnicalScoringService>()
            .Score(request.AssetId, request.DecisionAt, request.Bars);
        var output = new
        {
            Mode = "DeterministicStaticTechnicalScoring",
            PredictiveValidation = "NotEstablished",
            InputSha256 = Convert.ToHexString(SHA256.HashData(requestBytes)),
            ConfigurationSha256 = Convert.ToHexString(SHA256.HashData(configurationBytes)),
            Request = request,
            Configuration = configuration,
            Result = result
        };
        var payload = JsonSerializer.SerializeToUtf8Bytes(output, json);
        await using var stream = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            4096, useAsync: true);
        await stream.WriteAsync(payload, cancellationToken);
        Console.WriteLine($"StaticTechnicalScoringExecuted: {result.Status}; snapshot={result.SnapshotId}");
        return 0;
    }
}
