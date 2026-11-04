using System.Text.Json;
using AlgoTrader.Fundamental.Sources;

namespace JointAdmission;

public static class FundamentalIntervals
{
    public static Dictionary<DateOnly, JsonElement> Read(byte[] bytes, string symbol, DateOnly[] calendar)
    {
        var result = new Dictionary<DateOnly, JsonElement>();
        var expectedIndex = 0;
        using var reader = new StringReader(System.Text.Encoding.UTF8.GetString(bytes));
        while (reader.ReadLine() is { } line)
        {
            using var document = JsonDocument.Parse(line);
            var row = document.RootElement;
            if (row.GetProperty("symbol").GetString() != symbol)
            {
                continue;
            }
            var first = row.GetProperty("firstIndex").GetInt32();
            var end = row.GetProperty("endExclusive").GetInt32();
            if (first != expectedIndex || end <= first || end > calendar.Length
                || row.GetProperty("firstSession").GetString() != calendar[first].ToString("yyyy-MM-dd")
                || row.GetProperty("throughSession").GetString() != calendar[end - 1].ToString("yyyy-MM-dd")
                || row.GetProperty("coveredSessions").GetInt32() != end - first)
            {
                throw new InvalidDataException("Fundamental intervals must form the exact original calendar partition.");
            }
            expectedIndex = end;
            if (!row.GetProperty("complete").GetBoolean())
            {
                continue;
            }
            var values = row.GetProperty("valuesAtStart");
            var proof = row.GetProperty("debtQualificationSha256").GetString();
            if (values.GetArrayLength() != 9 || values.EnumerateArray().Any(value => value.ValueKind != JsonValueKind.Number || !double.IsFinite(value.GetDouble()))
                || row.GetProperty("missing").GetArrayLength() != 0 || row.GetProperty("debtQualificationPolicy").GetString() != SecDebtResolver.Policy
                || proof is null || proof.Length != 64 || !proof.All(Uri.IsHexDigit)
                || string.IsNullOrWhiteSpace(row.GetProperty("snapshotAtStart").GetString())
                || DateTimeOffset.Parse(row.GetProperty("decisionAtStart").GetString()!) > DateTimeOffset.Parse(calendar[first].ToString("yyyy-MM-dd") + "T23:59:59Z"))
            {
                throw new InvalidDataException("Complete fundamentals require finite v2 values, original snapshot and disjoint-debt proof.");
            }
            for (var index = first; index < end; index++)
            {
                result.Add(calendar[index], row.Clone());
            }
        }
        if (expectedIndex != calendar.Length)
        {
            throw new InvalidDataException("Missing issuer or incomplete fundamental partition.");
        }
        return result;
    }
}
