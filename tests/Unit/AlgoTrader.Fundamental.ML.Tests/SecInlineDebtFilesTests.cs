using System.Text.Json;
using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecInlineDebtFilesTests
{
    [TestCase("valid")]
    [TestCase("blocked")]
    [TestCase("traversal")]
    [TestCase("absolute")]
    [TestCase("hash")]
    [TestCase("status")]
    public async Task ReadAsync_InlineHtmlFiles_PreservesBindingOrRejectsInvalidEvidence(string kind)
    {
        var directory = Directory.CreateTempSubdirectory("inline-evidence-").FullName;
        try
        {
            var source = DebtTestSource.Capture(instance: DebtTestSource.Instance());
            await File.WriteAllTextAsync(Path.Combine(directory, "cal.xml"), source.Xml);
            await File.WriteAllTextAsync(Path.Combine(directory, "instance.xml"), source.InstanceXml);
            const string html = "<html xmlns='http://www.w3.org/1999/xhtml'/>";
            await File.WriteAllTextAsync(Path.Combine(directory, "issuer.htm"), html);
            var capture = new Dictionary<string, object?>
            {
                ["accession"] = source.Accession, ["status"] = "Captured", ["path"] = "cal.xml",
                ["sha256"] = source.Sha256, ["observedAt"] = source.ObservedAt, ["url"] = source.Url,
                ["instanceStatus"] = "Captured", ["instancePath"] = "instance.xml",
                ["instanceSha256"] = source.InstanceSha256, ["instanceObservedAt"] = source.InstanceObservedAt,
                ["instanceUrl"] = source.InstanceUrl, ["htmlStatus"] = "Captured", ["htmlPath"] = "issuer.htm",
                ["htmlSha256"] = DebtTestSource.Hash(html), ["htmlObservedAt"] = DebtTestSource.Observed.AddDays(1),
                ["htmlUrl"] = source.Url.Replace("issuer_cal.xml", "issuer.htm")
            };
            if (kind == "blocked")
            {
                capture["htmlStatus"] = "Blocked";
            }
            if (kind == "traversal")
            {
                capture["htmlPath"] = "../outside.htm";
            }
            if (kind == "absolute")
            {
                capture["htmlPath"] = Path.Combine(directory, "issuer.htm");
            }
            if (kind == "hash")
            {
                capture["htmlSha256"] = "forged";
            }
            if (kind == "status")
            {
                capture["htmlStatus"] = "Approved";
            }
            var json = JsonSerializer.Serialize(new { cik = DebtTestSource.Cik, companyFactsSha256 = "company-hash", captures = new[] { capture } });
            var path = Path.Combine(directory, "manifest.json");
            await File.WriteAllTextAsync(path, json);

            if (kind is "valid" or "blocked")
            {
                var result = await SecDebtCalculationFiles.ReadAsync(path, DebtTestSource.Hash(json), "company-hash", DebtTestSource.Cik);

                Assert.That(result[0].HtmlXml, Is.EqualTo(kind == "valid" ? html : null));
                Assert.That(DebtTestSource.Resolve(sources: result).Debt, Is.EqualTo(1000));
            }
            else
            {
                Assert.ThrowsAsync<InvalidDataException>(async () =>
                    await SecDebtCalculationFiles.ReadAsync(path, DebtTestSource.Hash(json), "company-hash", DebtTestSource.Cik));
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
