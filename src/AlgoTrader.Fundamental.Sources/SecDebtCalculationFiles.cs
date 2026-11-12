using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Fundamental.Sources;

public static class SecDebtCalculationFiles
{
    public static async Task<SecDebtCalculationSource[]> ReadAsync(string? manifestPath, string? manifestHash,
        string companyFactsHash, string cik, CancellationToken cancellationToken = default)
    {
        if (manifestPath is null && manifestHash is null)
        {
            return [];
        }
        if (string.IsNullOrWhiteSpace(manifestPath) || string.IsNullOrWhiteSpace(manifestHash))
        {
            throw new InvalidDataException("Both calculation-manifest path and checksum are required.");
        }
        var bytes = await File.ReadAllBytesAsync(manifestPath, cancellationToken);
        Verify(bytes, manifestHash);
        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        if (root.GetProperty("cik").GetString() != cik
            || !string.Equals(root.GetProperty("companyFactsSha256").GetString(), companyFactsHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Calculation manifest belongs to another issuer or CompanyFacts capture.");
        }
        var directory = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
        var prefix = directory + Path.DirectorySeparatorChar;
        var sources = new List<SecDebtCalculationSource>();
        var accessions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var capture in root.GetProperty("captures").EnumerateArray())
        {
            var accession = capture.GetProperty("accession").GetString()!;
            if (!accessions.Add(accession))
            {
                throw new InvalidDataException("Duplicate calculation accession.");
            }
            var status = capture.GetProperty("status").GetString();
            if (status == "Blocked" && !string.IsNullOrWhiteSpace(capture.GetProperty("reason").GetString()))
            {
                continue;
            }
            if (status != "Captured")
            {
                throw new InvalidDataException("Unknown calculation capture status.");
            }
            var relative = capture.GetProperty("path").GetString()!;
            var path = Path.GetFullPath(Path.Combine(directory, relative));
            if (Path.IsPathRooted(relative) || !path.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Calculation capture must remain inside its manifest directory.");
            }
            var content = await File.ReadAllBytesAsync(path, cancellationToken);
            var hash = capture.GetProperty("sha256").GetString()!;
            Verify(content, hash);
            string? instanceXml = null;
            string? instanceHash = null;
            DateTimeOffset? instanceObserved = null;
            string? instanceUrl = null;
            if (capture.TryGetProperty("instanceStatus", out var declaredInstanceStatus)
                && declaredInstanceStatus.GetString() is not ("Captured" or "Blocked"))
            {
                throw new InvalidDataException("Unknown instance capture status.");
            }
            if (capture.TryGetProperty("instanceStatus", out var instanceStatus) && instanceStatus.GetString() == "Captured")
            {
                var instanceRelative = capture.GetProperty("instancePath").GetString()!;
                var instancePath = Path.GetFullPath(Path.Combine(directory, instanceRelative));
                if (Path.IsPathRooted(instanceRelative) || !instancePath.StartsWith(prefix, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Instance capture must remain inside its manifest directory.");
                }
                var instanceBytes = await File.ReadAllBytesAsync(instancePath, cancellationToken);
                instanceHash = capture.GetProperty("instanceSha256").GetString();
                Verify(instanceBytes, instanceHash!);
                instanceXml = Encoding.UTF8.GetString(instanceBytes);
                instanceObserved = capture.GetProperty("instanceObservedAt").GetDateTimeOffset().ToUniversalTime();
                instanceUrl = capture.GetProperty("instanceUrl").GetString();
            }
            string? htmlXml = null;
            string? htmlHash = null;
            DateTimeOffset? htmlObserved = null;
            string? htmlUrl = null;
            if (capture.TryGetProperty("htmlStatus", out var htmlStatus))
            {
                if (htmlStatus.GetString() is not ("Captured" or "Blocked"))
                {
                    throw new InvalidDataException("Unknown inline HTML capture status.");
                }
                if (htmlStatus.GetString() == "Captured")
                {
                    var htmlRelative = capture.GetProperty("htmlPath").GetString()!;
                    var htmlPath = Path.GetFullPath(Path.Combine(directory, htmlRelative));
                    if (Path.IsPathRooted(htmlRelative) || !htmlPath.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException("Inline HTML capture must remain inside its manifest directory.");
                    }
                    var htmlBytes = await File.ReadAllBytesAsync(htmlPath, cancellationToken);
                    htmlHash = capture.GetProperty("htmlSha256").GetString();
                    Verify(htmlBytes, htmlHash!);
                    htmlXml = Encoding.UTF8.GetString(htmlBytes);
                    htmlObserved = capture.GetProperty("htmlObservedAt").GetDateTimeOffset().ToUniversalTime();
                    htmlUrl = capture.GetProperty("htmlUrl").GetString();
                }
            }
            sources.Add(new(accession, Encoding.UTF8.GetString(content), hash,
                capture.GetProperty("observedAt").GetDateTimeOffset().ToUniversalTime(), capture.GetProperty("url").GetString()!,
                instanceXml, instanceHash, instanceObserved, instanceUrl, htmlXml, htmlHash, htmlObserved, htmlUrl));
        }
        return sources.ToArray();
    }

    private static void Verify(byte[] bytes, string expected)
    {
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Retained calculation evidence checksum mismatch.");
        }
    }
}
