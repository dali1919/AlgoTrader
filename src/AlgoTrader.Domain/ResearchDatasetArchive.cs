using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Domain;

public static class ResearchDatasetArchive
{
    private const int MaximumArchiveCharacters = 20_000_000;

    public static string Export(PortableResearchDataset package)
    {
        var payload = JsonSerializer.Serialize(Canonicalize(package));
        var archive = JsonSerializer.Serialize(new ResearchDatasetEnvelope(payload, Hash(payload)));
        Require(archive.Length <= MaximumArchiveCharacters, "Research archive exceeds the transport bound.");
        return archive;
    }

    public static PortableResearchDataset Import(string archive)
    {
        Require(!string.IsNullOrWhiteSpace(archive) && archive.Length <= MaximumArchiveCharacters, "Invalid research archive size.");
        var envelope = JsonSerializer.Deserialize<ResearchDatasetEnvelope>(archive)
            ?? throw new InvalidDataException("Missing research envelope.");
        if (envelope.PayloadJson is null || !string.Equals(Hash(envelope.PayloadJson), envelope.Sha256, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Research archive checksum mismatch.");
        }
        var package = JsonSerializer.Deserialize<PortableResearchDataset>(envelope.PayloadJson)
            ?? throw new InvalidDataException("Missing research package.");
        return Canonicalize(package);
    }

    private static PortableResearchDataset Canonicalize(PortableResearchDataset package)
    {
        ArgumentNullException.ThrowIfNull(package);
        Require(package.SchemaVersion == 1, "Unsupported research archive schema.");
        var context = AnalysisContractIntegrity.Canonicalize(package.Context);
        var catalog = InstrumentCatalog.Canonicalize(package.Catalog);
        var dataset = TrainingDatasetIntegrity.Canonicalize(package.Dataset);
        Require(dataset.CatalogVersionId == catalog.Id && catalog.Instruments.Any(row => row.Id == dataset.InstrumentId),
            "Dataset identity is absent from the frozen catalog.");
        Require(dataset.Observations.All(row => row.AsOf <= context.AsOfUtc), "Dataset features extend beyond the package cutoff.");
        Require(package.Sources is { Length: > 0 and <= 10000 } && package.Sources.Length == context.Inputs.Length,
            "Every frozen source needs exactly one retained payload.");
        var remaining = context.Inputs.ToDictionary(row => (row.Family, row.VersionId));
        var sources = new List<ResearchSourcePayload>();
        foreach (var source in package.Sources)
        {
            Require(source is not null && source.Reference is not null && source.PayloadJson is { Length: > 0 and <= 1000000 },
                "Invalid retained source payload.");
            if (!remaining.Remove((source!.Reference.Family, source.Reference.VersionId), out var reference)
                || !string.Equals(reference.ContentHash, source.Reference.ContentHash, StringComparison.OrdinalIgnoreCase)
                || reference.AvailableAtUtc != source.Reference.AvailableAtUtc || Hash(source.PayloadJson) != reference.ContentHash)
            {
                throw new ArgumentException("Retained source identity, availability or checksum differs from its manifest.");
            }
            using var document = JsonDocument.Parse(source.PayloadJson);
            Require(document.RootElement.ValueKind == JsonValueKind.Object, "Retained source payload must be a JSON object.");
            sources.Add(new(reference, source.PayloadJson));
        }
        return package with
        {
            Context = context,
            Catalog = catalog,
            Dataset = dataset,
            Sources = sources.OrderBy(row => row.Reference.Family, StringComparer.Ordinal)
                .ThenBy(row => row.Reference.VersionId, StringComparer.Ordinal).ToArray()
        };
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static void Require([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new ArgumentException(message);
        }
    }
}
