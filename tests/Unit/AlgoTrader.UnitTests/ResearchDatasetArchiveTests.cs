using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;

namespace AlgoTrader.UnitTests;

public sealed class ResearchDatasetArchiveTests
{
    [Test]
    public void Export_CompleteCrossSourcePackage_RoundTripsDeterministically()
    {
        var package = Package();

        var archive = ResearchDatasetArchive.Export(package);
        var imported = ResearchDatasetArchive.Import(archive);

        Assert.That(ResearchDatasetArchive.Export(imported), Is.EqualTo(archive));
        Assert.That(imported.Sources.Select(row => row.Reference.Family), Is.EqualTo(new[] { "document", "macro", "market" }));
        Assert.That(imported.Catalog.Bindings.Single().IsProxy, Is.True);
        Assert.That(imported.Context.TemporalMode, Is.EqualTo("HistoricalReconstruction"));
        Assert.That(imported.Dataset.Observations.Single().Values, Is.EqualTo(new[] { 0.01 }));
        Assert.That(ResearchDatasetArchive.Export(package with { Sources = package.Sources.Reverse().ToArray(),
            Context = package.Context with { Inputs = package.Context.Inputs.Reverse().ToArray() } }), Is.EqualTo(archive));
    }

    [TestCase("hash")]
    [TestCase("missing")]
    [TestCase("extra")]
    [TestCase("duplicate")]
    [TestCase("catalog")]
    [TestCase("instrument")]
    [TestCase("version")]
    [TestCase("future")]
    [TestCase("date")]
    [TestCase("empty")]
    [TestCase("reference-date")]
    [TestCase("reference-hash")]
    public void Export_InvalidPackage_Rejects(string defect)
    {
        var p = Package();
        var invalid = defect switch
        {
            "hash" => p with { Sources = [p.Sources[0] with { PayloadJson = "changed" }, .. p.Sources.Skip(1)] },
            "missing" => p with { Sources = p.Sources.Skip(1).ToArray() },
            "extra" => p with { Sources = [.. p.Sources, p.Sources[0] with { Reference = p.Sources[0].Reference with { VersionId = "extra" } }] },
            "duplicate" => p with { Sources = [p.Sources[0], p.Sources[0], p.Sources[2]] },
            "catalog" => p with { Dataset = p.Dataset with { CatalogVersionId = "unknown" } },
            "instrument" => p with { Dataset = p.Dataset with { InstrumentId = "unknown" } },
            "version" => p with { SchemaVersion = 2 },
            "future" => p with { Dataset = p.Dataset with { Observations = [p.Dataset.Observations[0] with { AvailableAt = DateTimeOffset.MaxValue }] } },
            "date" => p with { Context = p.Context with { AsOfUtc = p.Context.AsOfUtc.AddDays(-1) } },
            "reference-date" => p with { Sources = [p.Sources[0] with { Reference = p.Sources[0].Reference with { AvailableAtUtc = p.Context.AsOfUtc.AddTicks(-1) } }, .. p.Sources.Skip(1)] },
            "reference-hash" => p with { Sources = [p.Sources[0] with { Reference = p.Sources[0].Reference with { ContentHash = new string('B', 64) } }, .. p.Sources.Skip(1)] },
            _ => p with { Sources = [], Context = p.Context with { Inputs = [] } }
        };

        Assert.Throws<ArgumentException>(() => ResearchDatasetArchive.Export(invalid));
    }

    [Test]
    public void Import_ChangedArchiveBytes_RejectsChecksumMismatch()
    {
        var archive = ResearchDatasetArchive.Export(Package());
        var envelope = JsonSerializer.Deserialize<ResearchDatasetEnvelope>(archive)!;

        Assert.Throws<InvalidDataException>(() => ResearchDatasetArchive.Import(JsonSerializer.Serialize(envelope with { PayloadJson = envelope.PayloadJson + " " })));
        Assert.Throws<ArgumentException>(() => ResearchDatasetArchive.Import(""));
    }

    private static PortableResearchDataset Package()
    {
        var at = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var sources = new[] { "market", "macro", "document" }.Select(family =>
        {
            var json = "{\"family\":\"" + family + "\"}";
            return new ResearchSourcePayload(new(family, family + "-v1", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))), at), json);
        }).ToArray();
        var catalog = new InstrumentCatalogSnapshot("catalog", [new("instrument", "SPY", "S&P proxy", "USD", "NYSE", "UTC", "ETF", "US")],
            [new("SPX", "US index")], [new("instrument", "provider", "SPY", new(2016, 1, 1))],
            [new("SPX", "instrument", true, "Fixed ex-post proxy", new(2016, 1, 1))], [new("default", "SPX", new(2016, 1, 1))]);
        return new(1, new("research", at, 2, "days", "HistoricalReconstruction", "v1", ["SPY"],
            sources.Select(row => row.Reference).ToArray(), "v1", new string('A', 64)), catalog,
            new("dataset", "catalog", "instrument", "research", new("features", ["return"], "Prior return"),
                new("outcome", 2, "Two calendar days"), [new("event", at, at, [0.01])],
                [new("event", at, at.AddDays(2), at.AddDays(2), true, 0.02)]), sources);
    }
}
