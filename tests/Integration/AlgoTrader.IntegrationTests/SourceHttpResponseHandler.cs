using System.Net;

namespace AlgoTrader.IntegrationTests;

internal sealed class SourceHttpResponseHandler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var result = response(request);
        result.RequestMessage = request;
        return Task.FromResult(result);
    }
}
