using System.Security.Cryptography;
using System.Text.Json;
using HistoricalQualification;

namespace JointAdmission.Tests;

public sealed class ExportFixture : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "joint-admission-" + Guid.NewGuid());
    public string Output => Path.Combine(Root, "output");
    public AdmissionPolicy Policy { get; private set; }

    public ExportFixture(bool complete = true, bool badDebt = false, bool priceConflict = false, bool noncashEvent = false)
    {
        Directory.CreateDirectory(Root);
        var first = new DateOnly(2025, 1, 1);
        var days = Enumerable.Range(0, 300).Select(first.AddDays).ToArray();
        var closes = Enumerable.Range(0, 300).Select(index => 100 + 0.1 * index + Math.Sin(index * 0.05)).ToArray();
        var primary = Write("primary.json", new
        {
            meta = new { symbol = "TEST", currency = "USD", interval = "1day", type = "Common Stock", exchange_timezone = "America/New_York" },
            values = days.Select((day, index) => new { datetime = day.ToString("yyyy-MM-dd"), open = closes[index].ToString(System.Globalization.CultureInfo.InvariantCulture),
                high = (closes[index] + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), low = (closes[index] - 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                close = closes[index].ToString(System.Globalization.CultureInfo.InvariantCulture) })
        });
        var reference = Write("reference.json", new
        {
            chart = new
            {
                error = (string?)null,
                result = new[] { new { meta = new { symbol = "TEST", currency = "USD", exchangeTimezoneName = "America/New_York", dataGranularity = "1d" },
                    timestamp = days.Select(day => new DateTimeOffset(day.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero).ToUnixTimeSeconds()),
                    indicators = new { quote = new[] { new { open = closes.Select((value, index) => priceConflict && index == 220 ? value + 10 : value),
                        high = closes.Select(value => value + 1), low = closes.Select(value => value - 1), close = closes } } },
                    events = noncashEvent ? new Dictionary<string, object> { ["splits"] = new Dictionary<string, object> { ["event"] = new { date = new DateTimeOffset(days[250].ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero).ToUnixTimeSeconds() } } } : [] } }
            }
        });
        var calendar = Write("calendar.json", days.Select(day => new { session = day.ToString("yyyy-MM-dd"), close = day.ToString("yyyy-MM-dd") + "T21:00:00Z" }));
        var fundamentals = Write("fundamentals.jsonl", new { symbol = "TEST", firstIndex = 0, endExclusive = 300, firstSession = days[0].ToString("yyyy-MM-dd"),
            throughSession = days[^1].ToString("yyyy-MM-dd"), coveredSessions = 300, complete, valuesAtStart = Enumerable.Repeat(0.2, 9), missing = Array.Empty<string>(),
            debtQualificationPolicy = badDebt ? "LegacyV1" : "SEC-BalanceSheet-DisjointDebt-v2", debtQualificationSha256 = new string('b', 64),
            snapshotAtStart = "synthetic-test-fixture", decisionAtStart = days[0].ToString("yyyy-MM-dd") + "T21:00:00Z" });
        var document = Write("review.txt", "synthetic test review");
        var scope = new ReviewedScope("TEST", "0000000001", "test-common", "SplitAdjustedOHLCNoDividends", "ReviewedCommonShareContinuity", "ReviewedPriceReturnEvents",
            [primary], reference, [document], [new SecurityInterval("test-common", "0000000001", "TwelveData", "TEST", first, days[^1].AddDays(1), "synthetic fixture", DateTimeOffset.Parse("2025-12-01T00:00:00Z"))], []);
        Policy = new("joint-reconstruction-admission-v1", "HistoricalReconstruction", first, days[^1], DateTimeOffset.Parse("2026-01-01T00:00:00Z"), calendar, fundamentals, [scope], []);
    }

    public EvidenceSource Write(string name, object value)
    {
        var path = Path.Combine(Root, name);
        File.WriteAllText(path, JsonSerializer.Serialize(value));
        return new(name, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), DateTimeOffset.Parse("2025-12-15T00:00:00Z"), []);
    }

    public object Run(AdmissionPolicy? policy = null)
    {
        var source = Write("policy.json", policy ?? Policy);
        return AdmissionExport.Run(Path.Combine(Root, source.Path), source.Sha256, Output);
    }

    public void Dispose() => Directory.Delete(Root, true);
}
