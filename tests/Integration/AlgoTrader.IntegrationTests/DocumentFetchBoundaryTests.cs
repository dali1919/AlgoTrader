using System.Net;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.IntegrationTests;

public sealed class DocumentFetchBoundaryTests
{
    [TestCase("http://www.federalreserve.gov/document")]
    [TestCase("file:///etc/passwd")]
    [TestCase("https://127.0.0.1/document")]
    [TestCase("https://[::1]/document")]
    [TestCase("https://10.0.0.1/document")]
    [TestCase("https://172.16.0.1/document")]
    [TestCase("https://192.168.1.1/document")]
    [TestCase("https://169.254.169.254/latest/meta-data")]
    [TestCase("https://localhost/document")]
    [TestCase("https://federalreserve.gov.attacker.invalid/document")]
    [TestCase("https://user:password@www.federalreserve.gov/document")]
    [TestCase("https://www.federalreserve.gov:8443/document")]
    [Property("Requirement", "DBR-111")]
    public async Task FetchDocumentAsync_ForbiddenInitialTarget_RejectsWithoutNetworkCall(string target)
    {
        // Arrange
        var calls = 0;
        using var client = new HttpClient(new CallbackHandler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        // Act
        var result = await new SafePageFetcher(client).FetchDocumentAsync(target, null, null, CancellationToken.None);

        // Assert
        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Is.EqualTo("DisallowedUrl"));
        Assert.That(calls, Is.Zero);
    }

    [TestCase("https://127.0.0.1/document")]
    [TestCase("https://[::1]/document")]
    [TestCase("https://10.0.0.1/document")]
    [TestCase("https://169.254.169.254/latest/meta-data")]
    [TestCase("file:///etc/passwd")]
    [TestCase("https://user:password@www.federalreserve.gov/document")]
    [TestCase("https://www.federalreserve.gov:8443/document")]
    [Property("Requirement", "DBR-111")]
    public async Task FetchDocumentAsync_ForbiddenRedirect_RejectsBeforeFollowingTarget(string target)
    {
        // Arrange
        var calls = 0;
        using var client = new HttpClient(new CallbackHandler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri(target) } };
        }));

        // Act
        var result = await new SafePageFetcher(client).FetchDocumentAsync("https://www.federalreserve.gov/document", null, null, CancellationToken.None);

        // Assert
        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Is.EqualTo("DisallowedRedirect"));
        Assert.That(calls, Is.EqualTo(1));
    }

    private sealed class CallbackHandler(Func<HttpRequestMessage, HttpResponseMessage> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(callback(request));
    }
}

