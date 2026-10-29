using System.Net;
using System.Net.Http.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Technical.ML;
using NativeProspective;

if (args.Length == 3 && args[0] == "export")
{
    var campaign = new ProspectiveCampaign(args[1]);
    await using var destination = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write, FileShare.None);
    await System.Text.Json.JsonSerializer.SerializeAsync(destination, campaign.Snapshot(), ProspectiveJson.Options);
    return;
}
if (!(args.Length == 7 && args[0] == "register") && !(args.Length == 4 && args[0] == "tick"))
{
    throw new ArgumentException("register protocol.json calendar.json loopback-url new-ledger.db protocol-commit expected-protocol-sha256 | tick loopback-url ledger.db new-snapshot.json | export ledger.db new-snapshot.json");
}
var url = new Uri(args[0] == "register" ? args[3] : args[1]);
if (url.Scheme != "http" || !url.IsLoopback || url.UserInfo.Length != 0 || url.AbsolutePath != "/" || url.Query.Length != 0)
{
    throw new ArgumentException("An authenticated loopback native host is required.");
}
using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false };
using var client = new HttpClient(handler) { BaseAddress = url, Timeout = TimeSpan.FromMinutes(10) };
client.DefaultRequestHeaders.Add("X-Admin-Token", Environment.GetEnvironmentVariable("ALGOTRADER_ADMIN_TOKEN")
    ?? throw new InvalidOperationException("Set ALGOTRADER_ADMIN_TOKEN in the process environment."));
async Task<T> ReadAsync<T>(HttpResponseMessage response)
{
    using (response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Native host refused the research operation: HTTP {(int)response.StatusCode}.");
        }
        return await response.Content.ReadFromJsonAsync<T>(ProspectiveJson.Options) ?? throw new InvalidDataException("Missing native response.");
    }
}
if (args[0] == "register")
{
    if (File.Exists(args[4]))
    {
        throw new InvalidOperationException("Registration requires a new ledger. Inspect existing state rather than retraining.");
    }
    var raw = await File.ReadAllTextAsync(args[1]);
    var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));
    if (!string.Equals(digest, args[6], StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidDataException("Protocol file differs from the registered Git commit digest.");
    }
    var settings = ProspectiveSettings.Parse(raw);
    var calendar = ProspectiveJson.Decode<TradingCalendarSnapshot>(await File.ReadAllTextAsync(args[2]));
    var request = new NativeTechnicalTrainingRequest(settings.Symbols, settings.From, DateTimeOffset.UtcNow,
        settings.FitBoundary.AddYears(-2), settings.FitBoundary, [new("Short", 5, [-.03, -.01, .01, .03])], TechnicalMlAlgorithm.LightGbm);
    var artifact = await ReadAsync<System.Text.Json.JsonElement>(await client.PostAsJsonAsync("api/technical/models/train", request, ProspectiveJson.Options));
    var id = artifact.GetProperty("id").GetString() ?? throw new InvalidDataException("Missing artifact ID.");
    var bundle = await ReadAsync<NativeTechnicalModel>(await client.GetAsync("api/technical/models/" + Uri.EscapeDataString(id)));
    var campaign = new ProspectiveCampaign(args[4]);
    campaign.Register(new(raw, args[5], id, bundle, calendar, DateTimeOffset.UtcNow));
    Console.WriteLine("Registered frozen candidate and future schedule; no prospective result is available yet.");
    return;
}
var retained = new ProspectiveCampaign(args[2]);
var registration = retained.Registration;
var specification = ProspectiveSettings.Parse(registration.ProtocolJson);
var sessions = ProspectiveCampaign.Schedule(registration);
var now = DateTimeOffset.UtcNow;
var index = Array.FindLastIndex(sessions, day => day.CloseUtc <= now);
if (index < 0)
{
    throw new InvalidOperationException("The first prospective decision has not closed yet.");
}
if (index >= 130 && now >= sessions[^1].CloseUtc!.Value.AddDays(5))
{
    throw new InvalidOperationException("Collection is outside the registered outcome schedule; inspect the frozen campaign.");
}
var synchronization = await ReadAsync<System.Text.Json.JsonElement>(await client.PostAsync("api/data/market/bootstrap", null));
if (synchronization.GetProperty("errors").GetArrayLength() != 0
    || !synchronization.GetProperty("coverage").EnumerateArray().All(row => row.GetProperty("isComplete").GetBoolean())
    || !synchronization.GetProperty("coverage").EnumerateArray().Select(row => row.GetProperty("symbol").GetString()).Order()
        .SequenceEqual(specification.Symbols.Order())
    || synchronization.GetProperty("providersUsed").EnumerateArray().Any(row => row.GetString() != "Alpaca"))
{
    throw new InvalidDataException("Native collection is incomplete or outside the frozen Alpaca source profile.");
}
var issue = index < specification.DecisionSessions;
var issued = new List<NativeTechnicalPrediction>();
foreach (var symbol in specification.Symbols)
{
    var id = ProspectiveCampaign.RequestId(specification.Id, sessions[index].Date, symbol);
    if (!issue)
    {
        id += "-outcome";
    }
    using var previous = await client.GetAsync("api/technical/predictions/" + Uri.EscapeDataString(id));
    NativeTechnicalPrediction prediction;
    if (previous.StatusCode == HttpStatusCode.NotFound)
    {
        var request = new NativeTechnicalPredictionRequest(id, registration.ModelArtifactId, symbol, specification.From,
            DateTimeOffset.UtcNow, "StrictObservedAsOf");
        prediction = await ReadAsync<NativeTechnicalPrediction>(await client.PostAsJsonAsync("api/technical/predictions", request, ProspectiveJson.Options));
    }
    else
    {
        prediction = await ReadAsync<NativeTechnicalPrediction>(previous);
    }
    issued.Add(prediction);
}
var snapshot = System.Text.Json.JsonSerializer.SerializeToElement(retained.Snapshot(), ProspectiveJson.Options);
var status = snapshot.GetProperty("schedule").EnumerateArray().FirstOrDefault(day => day.GetProperty("session").GetString() == sessions[index].Date.ToString("yyyy-MM-dd"));
if (issue && status.ValueKind != System.Text.Json.JsonValueKind.Undefined
    && status.GetProperty("status").GetString() is "AwaitingIssue")
{
    retained.Issue(issued.ToArray());
}
retained.Settle(issued.Select(prediction => prediction.Input).ToArray());
await using var output = new FileStream(args[3], FileMode.CreateNew, FileAccess.Write, FileShare.None);
await System.Text.Json.JsonSerializer.SerializeAsync(output, retained.Snapshot(), ProspectiveJson.Options);
Console.WriteLine("Native issue/outcome processing complete. Inspect the immutable schedule statuses in the snapshot.");
