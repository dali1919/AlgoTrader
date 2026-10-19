using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("QuantSupplement")]
[Category("Offline")]
public sealed class MultilingualExtractionSupplementTests
{
    [Test]
    [Property("Requirement", "DBR-044")]
    public async Task FetchDocumentAsync_AnnotatedMultilingualHtml_PreservesTextNumbersAndRawBytesAsync()
    {
        // Arrange: manually annotated synthetic reference; no natural-corpus quality claim.
        using var corpus = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(
            TestContext.CurrentContext.TestDirectory, "Catalog", "multilingual-extraction-reference.json")));
        Assert.That(corpus.RootElement.GetArrayLength(), Is.EqualTo(5));
        foreach (var entry in corpus.RootElement.EnumerateArray())
        {
            var id = entry.GetProperty("id").GetString();
            var html = entry.GetProperty("html").GetString() ?? throw new InvalidDataException("Missing HTML.");
            var expected = entry.GetProperty("expected").GetString();
            using var http = new HttpClient(new SupplementHttpHandler(_ => new(HttpStatusCode.OK)
            {
                Content = new StringContent(html, Encoding.UTF8, "text/html")
            }));

            // Act
            var result = await new SafePageFetcher(http).FetchDocumentAsync(
                "https://www.ecb.europa.eu/fixture", null, null, CancellationToken.None);

            // Assert: independent full-text oracle catches loss, ordering and boilerplate contamination.
            Assert.That(result.Success, Is.True, id);
            Assert.That(result.RawComplete, Is.True, id);
            Assert.That(result.IsPartial, Is.False, id);
            Assert.That(result.RawBytes, Is.EqualTo(Encoding.UTF8.GetBytes(html)), id);
            Assert.That(Regex.Replace(result.Text ?? string.Empty, @"\s+", " ").Trim(), Is.EqualTo(expected), id);
        }
    }
}
