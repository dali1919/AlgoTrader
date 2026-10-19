using System.Net;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("QuantSupplement")]
[Category("Offline")]
public sealed class NetworkBoundarySupplementTests
{
    [TestCase("https://2130706433/fixture")]
    [TestCase("https://0x7f000001/fixture")]
    [TestCase("https://[::ffff:127.0.0.1]/fixture")]
    [TestCase("https://[fe80::1]/fixture")]
    [TestCase("https://[fd00::1]/fixture")]
    [TestCase("https://100.64.0.1/fixture")]
    [TestCase("https://0.0.0.0/fixture")]
    [TestCase("https://www.federalreserve.gov.attacker.invalid/fixture")]
    [TestCase("https://www.federalreserve.gov@127.0.0.1/fixture")]
    [TestCase("https://www.federalreserve.gov:444/fixture")]
    [TestCase("ftp://www.federalreserve.gov/fixture")]
    [Property("Requirement", "DBR-111")]
    public async Task FetchDocumentAsync_AlternatePrivateAndConfusedAuthorityForms_BlockInitialAndRedirectRequestsAsync(string target)
    {
        // Arrange
        var calls = 0;
        using var http = new HttpClient(new SupplementHttpHandler(_ =>
        {
            calls++;
            return new(HttpStatusCode.TemporaryRedirect) { Headers = { Location = new Uri(target) } };
        }));
        var fetcher = new SafePageFetcher(http);

        // Act
        var initial = await fetcher.FetchDocumentAsync(target, null, null, CancellationToken.None);
        var initialCalls = calls;
        var redirected = await fetcher.FetchDocumentAsync("https://www.federalreserve.gov/fixture", null, null, CancellationToken.None);

        // Assert: handler is reached only for the allowed origin, never for the forbidden authority.
        Assert.That(initial.Success, Is.False);
        Assert.That(initial.Error, Is.EqualTo("DisallowedUrl"));
        Assert.That(initialCalls, Is.Zero);
        Assert.That(redirected.Success, Is.False);
        Assert.That(redirected.Error, Is.EqualTo("DisallowedRedirect"));
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    [Property("Requirement", "DBR-111")]
    public async Task FetchDocumentAsync_AllowedRelativeRedirectThenPrivateHop_ValidatesEveryHopAsync()
    {
        // Arrange
        var visited = new List<string>();
        using var http = new HttpClient(new SupplementHttpHandler(request =>
        {
            visited.Add(request.RequestUri?.AbsoluteUri ?? string.Empty);
            return new(HttpStatusCode.PermanentRedirect)
            {
                Headers = { Location = visited.Count == 1 ? new Uri("/next", UriKind.Relative) : new Uri("https://169.254.169.254/latest/meta-data/") }
            };
        }));

        // Act
        var result = await new SafePageFetcher(http).FetchDocumentAsync("https://www.federalreserve.gov/fixture", null, null, CancellationToken.None);

        // Assert
        Assert.That(result.Error, Is.EqualTo("DisallowedRedirect"));
        Assert.That(visited, Is.EqualTo(new[] { "https://www.federalreserve.gov/fixture", "https://www.federalreserve.gov/next" }));
    }

    [Test]
    [Property("Requirement", "DBR-111")]
    public async Task FetchDocumentAsync_AllowedRedirectLoop_StopsAfterSixRequestsAsync()
    {
        // Arrange
        var calls = 0;
        using var http = new HttpClient(new SupplementHttpHandler(_ =>
        {
            calls++;
            return new(HttpStatusCode.Redirect) { Headers = { Location = new Uri("/loop", UriKind.Relative) } };
        }));

        // Act
        var result = await new SafePageFetcher(http).FetchDocumentAsync("https://www.ecb.europa.eu/fixture", null, null, CancellationToken.None);

        // Assert
        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Is.EqualTo("TooManyRedirects"));
        Assert.That(calls, Is.EqualTo(6));
    }
}
