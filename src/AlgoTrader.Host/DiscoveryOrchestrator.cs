using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class DiscoveryOrchestrator(ResearchArchive archive, string connection, AlgoTrader.HostV6.DataHubOptions universe)
{
    public async Task<DiscoveryTrainResponse> RunAsync(DiscoveryTrainRequest request, CancellationToken cancellationToken)
    {
        if (request.Cutoff > DateTimeOffset.UtcNow || request.MaximumDocuments is < 1 or > 10000 || request.Market.Length is < 1 or > 500000 || request.Market.Select(x => x.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).Count() > universe.MaxAssets)
        {
            throw new ArgumentException("Invalid cutoff, data size or asset count");
        }

        if (request.Settings is not null && request.Settings.MaxAssets > universe.MaxAssets)
        {
            throw new ArgumentException("LearningSettings.MaxAssets exceeds configured universe limit");
        }

        var effectiveSettings = request.Settings ?? new LearningSettings(MaxAssets: universe.MaxAssets);
        var dataset = await archive.ReadWindowAsync(request.Market.Min(x => x.At).AddDays(-effectiveSettings.PrecursorDays), request.Cutoff, request.MaximumDocuments, cancellationToken);
        var docs = dataset.Documents;
        var inputJson = JsonSerializer.Serialize(new
        {
            request.Cutoff,
            Settings = effectiveSettings,
            Market = request.Market.OrderBy(x => x.Symbol).ThenBy(x => x.At),
            Documents = docs.OrderBy(x => x.Id)
        });
        var inputHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(inputJson)));
        var clusters = SemanticEvidenceClustering.Cluster(docs, request.Cutoff);
        // Phase B uses only fold-local training and evidence available at each fold.
        var report = DiscoveryLearningPipeline.Run(request.Market, docs, request.Cutoff, effectiveSettings);
        var runId = Guid.NewGuid().ToString("N");
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE IF NOT EXISTS discovery_runs (id TEXT PRIMARY KEY,cutoff TEXT NOT NULL,created_at TEXT NOT NULL,report_json TEXT NOT NULL)";
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO discovery_runs(id,cutoff,created_at,report_json) VALUES($id,$cutoff,$created,$json)";
            cmd.Parameters.AddWithValue("$id", runId);
            cmd.Parameters.AddWithValue("$cutoff", request.Cutoff.ToString("O"));
            cmd.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(new
            {
                Report = report,
                InputHash = inputHash,
                Settings = effectiveSettings,
                Coverage = dataset.Coverage,
                Inputs = JsonSerializer.Deserialize<JsonElement>(inputJson)
            }));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        return new(runId, docs.Length, clusters.Length, clusters.Count(c => c.Corroborated), report.PhaseA.Discovery.Shocks.Length, report.PhaseB.Length, report.Validation, new[] { "Corroboration means multiple publisher labels, not factual verification.", "Historical GDELT metadata is not original article text; snapshot timestamps are conservative.", "Model quality and trading profitability require independent real-data validation.", dataset.Coverage.Truncated ? "Document cap reached: stratified monthly sample; not complete coverage." : "All eligible documents in the requested window selected." }, dataset.Coverage, inputHash);
    }

    public async Task<string?> GetReportAsync(string id, CancellationToken cancellationToken)
    {
        if (id.Length != 32 || !id.All(Uri.IsHexDigit))
        {
            return null;
        }

        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT report_json FROM discovery_runs WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return (string?)await cmd.ExecuteScalarAsync(cancellationToken);
    }
}
