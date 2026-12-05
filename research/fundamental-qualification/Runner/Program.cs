using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Sources;
using FundamentalCoverage;

var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
if (args.Length is not (3 or 4))
{
    throw new ArgumentException("Expected inputs.json sessions.json new-output.jsonl [corporate-profile].");
}
var profile = args.Length == 4 ? args[3] : CorporateFeatureProfiles.Nine;
var featureNames = CorporateFeatureProfiles.Names(profile);
var inputs = JsonDocument.Parse(await File.ReadAllTextAsync(args[0])).RootElement;
var decisions = JsonDocument.Parse(await File.ReadAllTextAsync(args[1])).RootElement;
await using var output = new StreamWriter(new FileStream(args[2], FileMode.CreateNew));
var statuses = new List<object>();
await using var resolutions = new StreamWriter(new FileStream(args[2] + ".debt-resolutions.jsonl", FileMode.CreateNew));
var sessions = decisions.EnumerateArray().ToArray();
var closes = sessions.Select(session => session.GetProperty("close").GetDateTimeOffset()).ToArray();
foreach (var input in inputs.EnumerateArray())
{
    var symbol = input.GetProperty("symbol").GetString()!;
    var cik = input.GetProperty("cik").GetString()!;
    try
    {
        var bytes = await File.ReadAllBytesAsync(input.GetProperty("path").GetString()!);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (!string.Equals(hash, input.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Source checksum mismatch.");
        }
        var calculationPath = input.TryGetProperty("debtCalculationManifestPath", out var pathElement) ? pathElement.GetString() : null;
        var calculationHash = input.TryGetProperty("debtCalculationManifestSha256", out var hashElement) ? hashElement.GetString() : null;
        var calculations = await SecDebtCalculationFiles.ReadAsync(calculationPath, calculationHash, hash, cik);
        var audit = new List<SecDebtResolution>();
        var facts = FundamentalSourceParser.ParseSec(System.Text.Encoding.UTF8.GetString(bytes), cik,
            input.GetProperty("observedAt").GetDateTimeOffset(), hash,
            debtCalculationSources: calculations, debtResolutions: audit);
        foreach (var resolution in audit)
        {
            await resolutions.WriteLineAsync(JsonSerializer.Serialize(new { symbol, resolution }, options));
        }
        await resolutions.FlushAsync();
        var index = new FundamentalAsOfIndex(facts, FundamentalKnowledgeMode.HistoricalReconstruction);
        var builder = new CorporateFeatureBuilder();
        var boundaries = FundamentalCoverageIntervals.Boundaries(facts, closes, 180);
        var counts = new int[featureNames.Count];
        var complete = 0;
        var intervals = new List<object>();
        for (var interval = 0; interval < boundaries.Length - 1; interval++)
        {
            var first = boundaries[interval];
            var end = boundaries[interval + 1];
            var snapshot = builder.Build(symbol, cik, closes[first], index.Read(cik, closes[first]),
                FundamentalKnowledgeMode.HistoricalReconstruction, 180, profile);
            snapshot.Validate();
            var length = end - first;
            for (var feature = 0; feature < counts.Length; feature++)
            {
                counts[feature] += snapshot.Values[feature].HasValue ? length : 0;
            }
            var full = snapshot.Values.All(value => value.HasValue) && snapshot.HasQualifiedDebt();
            complete += full ? length : 0;
            intervals.Add(new
            {
                symbol,
                firstIndex = first,
                endExclusive = end,
                firstSession = sessions[first].GetProperty("session").GetString(),
                throughSession = sessions[end - 1].GetProperty("session").GetString(),
                coveredSessions = length,
                complete = full,
                profile,
                featureNames,
                valuesAtStart = snapshot.Values,
                snapshotAtStart = snapshot.Id,
                debtQualificationPolicy = profile == CorporateFeatureProfiles.Nine ? SecDebtResolver.Policy : null,
                debtQualificationSha256 = profile == CorporateFeatureProfiles.Nine && snapshot.HasQualifiedDebt()
                    ? snapshot.Dependencies.Single(fact => fact.Concept == FundamentalFeatureSnapshot.DebtQualificationConcept).SourceHash : null,
                missing = snapshot.FeatureNames.Where((_, i) => !snapshot.Values[i].HasValue).ToArray(),
                sourceSha256 = hash,
                decisionAtStart = closes[first]
            });
        }
        foreach (var interval in intervals)
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(interval, options));
        }
        statuses.Add(new
        {
            symbol,
            cik,
            status = "ParsedAndBuilt",
            facts = facts.Length,
            counts,
            complete,
            intervals = intervals.Count
        });
        Console.WriteLine(symbol + " audited: " + complete + " complete");
    }
    catch (Exception error) when (error is ArgumentException or InvalidOperationException or FormatException or KeyNotFoundException or IOException or InvalidDataException or JsonException)
    {
        statuses.Add(new
        {
            symbol,
            cik,
            status = "Blocked",
            error = error.GetType().Name,
            reason = error.Message
        });
        Console.WriteLine(symbol + " blocked: " + error.GetType().Name);
    }
    await output.FlushAsync();
    await File.WriteAllTextAsync(args[2] + ".statuses.json", JsonSerializer.Serialize(statuses, options));
}
