using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class CertificationCatalogTests
{
    private static string CatalogPath => Path.Combine(TestContext.CurrentContext.TestDirectory,
        "Catalog", "certification-requirements.json");

    [Test]
    public void Catalog_RequirementIdsAndCampaigns_PreserveAll124OriginalAssignments()
    {
        // Arrange
        using var catalog = JsonDocument.Parse(File.ReadAllText(CatalogPath));
        var rows = catalog.RootElement.GetProperty("Requirements").EnumerateArray().ToArray();
        var counts = new[] { 8, 10, 8, 8, 10, 12, 8, 10, 8, 8, 10, 8, 6, 10 };
        var campaigns = "ABCDEFGHIJKLMN".SelectMany((letter, index) =>
            Enumerable.Repeat(letter.ToString(), counts[index])).ToArray();

        // Act
        var identifiers = rows.Select(row => row.GetProperty("Id").GetString()).ToArray();
        var actualCampaigns = rows.Select(row => row.GetProperty("Campaign").GetString()).ToArray();

        // Assert
        Assert.That(identifiers, Is.EqualTo(Enumerable.Range(1, 124).Select(number => $"DBR-{number:000}")));
        Assert.That(actualCampaigns, Is.EqualTo(campaigns));
    }

    [Test]
    public void Catalog_AcceptanceSpecifications_HaveDistinctRequirementsAndExplicitOracles()
    {
        // Arrange
        using var catalog = JsonDocument.Parse(File.ReadAllText(CatalogPath));
        var rows = catalog.RootElement.GetProperty("Requirements").EnumerateArray().ToArray();

        // Act
        var titles = rows.Select(row => row.GetProperty("Requirement").GetString()).ToArray();
        var incomplete = rows.Where(row => new[] { "Requirement", "Given", "When", "Then", "Rationale" }
            .Any(field => (row.GetProperty(field).GetString()?.Trim().Length ?? 0) < 15)).ToArray();

        // Assert
        Assert.That(titles.Distinct().Count(), Is.EqualTo(124));
        Assert.That(incomplete, Is.Empty);
    }

    [Test]
    public void Catalog_OfflineAssessment_CannotGrantFullReleaseCertification()
    {
        // Arrange
        using var catalog = JsonDocument.Parse(File.ReadAllText(CatalogPath));
        var rows = catalog.RootElement.GetProperty("Requirements").EnumerateArray().ToArray();
        var allowed = new[] { "VerifiedOffline", "Partial", "NotRun", "Gap" };

        // Act
        var invalid = rows.Where(row => !allowed.Contains(row.GetProperty("Assessment").GetString())).ToArray();
        var verified = rows.Where(row => row.GetProperty("Assessment").GetString() == "VerifiedOffline").ToArray();

        // Assert
        Assert.That(catalog.RootElement.GetProperty("CertificationVerdict").GetString(), Is.EqualTo("NotReady"));
        Assert.That(invalid, Is.Empty);
        foreach (var row in verified)
        {
            Assert.That(row.GetProperty("Scope").GetString(), Is.EqualTo("SyntheticOfflineContract"));
            Assert.That(row.GetProperty("Tests").GetArrayLength(), Is.GreaterThan(0));
            Assert.That(row.GetProperty("GapIds").GetArrayLength(), Is.Zero);
            foreach (var test in row.GetProperty("Tests").EnumerateArray())
            {
                Assert.That(test.GetProperty("Evidence").GetArrayLength(), Is.GreaterThan(0));
            }
        }
    }

    [Test]
    public void Catalog_RetainedExecutionProofs_MatchHashesMethodsCaseCountsAndPassingResults()
    {
        // Arrange
        using var catalog = JsonDocument.Parse(File.ReadAllText(CatalogPath));
        var documents = new Dictionary<string, (string Hash, XDocument Xml)>(StringComparer.Ordinal);

        // Act / Assert
        foreach (var row in catalog.RootElement.GetProperty("Requirements").EnumerateArray())
        {
            foreach (var test in row.GetProperty("Tests").EnumerateArray())
            {
                foreach (var proof in test.GetProperty("Evidence").EnumerateArray())
                {
                    var name = proof.GetProperty("File").GetString() ?? throw new InvalidDataException("Missing proof path.");
                    const string prefix = "docs/certification/evidence/";
                    Assert.That(name, Does.StartWith(prefix));
                    if (!documents.TryGetValue(name, out var document))
                    {
                        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Evidence",
                            name[prefix.Length..].Replace('/', Path.DirectorySeparatorChar));
                        var bytes = File.ReadAllBytes(path);
                        document = (Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), XDocument.Load(path));
                        documents.Add(name, document);
                    }
                    var cases = document.Xml.Descendants("test-case").Where(node =>
                        (string?)node.Attribute("classname") == test.GetProperty("Class").GetString()
                        && (string?)node.Attribute("methodname") == test.GetProperty("Method").GetString()).ToArray();

                    Assert.That(document.Hash, Is.EqualTo(proof.GetProperty("Sha256").GetString()));
                    Assert.That(cases, Has.Length.EqualTo(proof.GetProperty("CaseCount").GetInt32()));
                    Assert.That(cases, Is.Not.Empty);
                    Assert.That(cases.Select(node => (string?)node.Attribute("result")), Is.All.EqualTo("Passed"));
                }
            }
        }
    }

    [Test]
    public void Catalog_CsvExport_PreservesTheCanonicalRequirementsAndAssessments()
    {
        // Arrange
        using var catalog = JsonDocument.Parse(File.ReadAllText(CatalogPath));
        var rows = catalog.RootElement.GetProperty("Requirements").EnumerateArray().ToArray();
        using var parser = new TextFieldParser(Path.Combine(TestContext.CurrentContext.TestDirectory,
            "Catalog", "certification-cases.csv"));
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        parser.ReadFields();
        var index = 0;

        // Act / Assert
        while (!parser.EndOfData)
        {
            var fields = parser.ReadFields() ?? throw new InvalidDataException("Missing CSV row.");
            Assert.That(fields, Has.Length.EqualTo(7));
            Assert.That(index, Is.LessThan(rows.Length));
            Assert.That(fields[0], Is.EqualTo(rows[index].GetProperty("Id").GetString()));
            Assert.That(fields[3], Is.EqualTo(rows[index].GetProperty("Requirement").GetString()));
            Assert.That(fields[4], Is.EqualTo(rows[index].GetProperty("Assessment").GetString()));
            index++;
        }
        Assert.That(index, Is.EqualTo(124));
    }

    [Test]
    public void Catalog_UnresolvedRequirements_AllHaveOwnedFollowupAndClosureCriteria()
    {
        // Arrange
        using var catalog = JsonDocument.Parse(File.ReadAllText(CatalogPath));
        using var register = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            TestContext.CurrentContext.TestDirectory, "Catalog", "gap-register.json")));
        var unresolved = catalog.RootElement.GetProperty("Requirements").EnumerateArray()
            .Where(row => row.GetProperty("Assessment").GetString() != "VerifiedOffline").ToArray();
        var gaps = register.RootElement.GetProperty("Gaps").EnumerateArray().ToArray();

        // Act
        var expected = unresolved.SelectMany(row => row.GetProperty("GapIds").EnumerateArray()
            .Select(gap => gap.GetString())).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var actual = gaps.Select(gap => gap.GetProperty("Id").GetString()).OrderBy(id => id, StringComparer.Ordinal).ToArray();

        // Assert
        Assert.That(actual, Is.EqualTo(expected));
        foreach (var gap in gaps)
        {
            Assert.That(gap.GetProperty("OwnerRole").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(gap.GetProperty("ClosureCriteria").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(gap.GetProperty("FollowUpLot").GetString(), Is.Not.Null.And.Not.Empty);
        }
    }
}
