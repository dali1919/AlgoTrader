using System.Text.Json;
using AlgoTrader.Fundamental.Sources;
using AlgoTrader.Fundamental.Features;

namespace JointAdmission;

public static class FundamentalIntervals
{
    public static Dictionary<DateOnly, JsonElement> Read(byte[] bytes, string symbol, DateOnly[] calendar,
        string profile = CorporateFeatureProfiles.Nine)
    {
        var result = new Dictionary<DateOnly, JsonElement>();
        var expectedIndex = 0;
        CorporateFeatureProfiles.Names(profile);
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
            var sourceProfile = row.TryGetProperty("profile", out var declaredProfile)
                ? declaredProfile.GetString() : CorporateFeatureProfiles.Nine;
            if (sourceProfile is not (CorporateFeatureProfiles.Nine or CorporateFeatureProfiles.Eight)
                || profile == CorporateFeatureProfiles.Nine && sourceProfile != CorporateFeatureProfiles.Nine)
            {
                throw new InvalidDataException("Fundamental source profile cannot be silently relabelled.");
            }
            var values = row.GetProperty("valuesAtStart");
            var expectedWidth = sourceProfile == CorporateFeatureProfiles.Nine ? 9 : 8;
            if (values.GetArrayLength() != expectedWidth
                || sourceProfile == CorporateFeatureProfiles.Eight && (!row.TryGetProperty("featureNames", out var names)
                    || !names.EnumerateArray().Select(value => value.GetString()).SequenceEqual(CorporateFeatureProfiles.Names(profile))))
            {
                throw new InvalidDataException("Fundamental values must match their declared ordered schema.");
            }
            var selected = SelectedValues(row, profile);
            var allFinite = selected.All(value => value.ValueKind == JsonValueKind.Number && double.IsFinite(value.GetDouble()));
            if (sourceProfile == CorporateFeatureProfiles.Eight && row.GetProperty("complete").GetBoolean() != allFinite)
            {
                throw new InvalidDataException("A canonical P8 completeness flag must agree with its eight finite values.");
            }
            if (profile == CorporateFeatureProfiles.Eight && !allFinite
                || profile == CorporateFeatureProfiles.Nine && !row.GetProperty("complete").GetBoolean())
            {
                continue;
            }
            var proof = row.TryGetProperty("debtQualificationSha256", out var debtProof) ? debtProof.GetString() : null;
            if (!allFinite || profile == CorporateFeatureProfiles.Nine && (row.GetProperty("missing").GetArrayLength() != 0
                    || row.GetProperty("debtQualificationPolicy").GetString() != SecDebtResolver.Policy
                    || proof is null || proof.Length != 64 || !proof.All(Uri.IsHexDigit))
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

    public static JsonElement[] SelectedValues(JsonElement row, string profile)
    {
        var values = row.GetProperty("valuesAtStart").EnumerateArray().ToArray();
        return profile == CorporateFeatureProfiles.Eight && values.Length == 9
            ? values.Where((_, index) => index != 3).ToArray() : values;
    }
}
