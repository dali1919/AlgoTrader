using NUnit.Framework;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
public sealed class CertificationCatalogTests
{
    private static string CatalogPath => Path.Combine(
        TestContext.CurrentContext.TestDirectory, "Catalog", "certification-cases.csv");

    [Test]
    public void Catalog_AllRequiredCasesExistExactlyOnce()
    {
        // Arrange
        var rows = File.ReadAllLines(CatalogPath).Skip(1).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        var identifiers = rows.Select(line => line.Split(',')[0]).ToArray();
        var expected = Enumerable.Range(1, 124).Select(number => $"DBR-{number:000}").ToArray();

        // Act
        var unique = identifiers.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();

        // Assert
        Assert.That(rows, Has.Length.EqualTo(124));
        Assert.That(unique, Is.EquivalentTo(expected));
    }

    [Test]
    public void Catalog_NoCaseIsPrematurelyCertified()
    {
        // Arrange
        var rows = File.ReadAllLines(CatalogPath).Skip(1).Where(line => !string.IsNullOrWhiteSpace(line));

        // Act
        var statuses = rows.Select(line => line.Split(',')[4]).Distinct().ToArray();

        // Assert
        Assert.That(statuses, Is.EquivalentTo(new[] { "NotRun" }));
    }

    [Test]
    public void Catalog_AllCasesHavePriorityAndExpectedEvidence()
    {
        // Arrange
        var rows = File.ReadAllLines(CatalogPath).Skip(1).Where(line => !string.IsNullOrWhiteSpace(line));

        // Act
        var malformed = rows.Where(line =>
        {
            var cells = line.Split(',');
            return cells.Length != 7 ||
                   !new[] { "P0", "P1" }.Contains(cells[2]) ||
                   string.IsNullOrWhiteSpace(cells[3]) ||
                   string.IsNullOrWhiteSpace(cells[5]);
        }).ToArray();

        // Assert
        Assert.That(malformed, Is.Empty);
    }
}
