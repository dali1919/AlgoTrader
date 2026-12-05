using System.Security.Cryptography;
using NativeFundamental;

namespace ScopeStudy;

public static class PreparedCorpus
{
    public static PreparedRow[] Read(string path, string expectedSha256, string horizon)
    {
        var bytes = File.ReadAllBytes(path);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Prepared corpus hash differs from the frozen input.");
        }
        var rows = File.ReadLines(path).Select(ResearchJson.Decode<PreparedRow>)
            .OrderBy(row => row.AsOf).ThenBy(row => row.Symbol, StringComparer.Ordinal).ToArray();
        StudyAdmission.Validate(rows);
        StudyTarget.ValidateRows(StudyTarget.Resolve(horizon), rows);
        return rows;
    }
}
