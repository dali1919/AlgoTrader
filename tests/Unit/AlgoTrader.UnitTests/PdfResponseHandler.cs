using System.Net;
using System.Net.Http.Headers;

namespace AlgoTrader.UnitTests;

internal sealed class PdfResponseHandler(byte[] bytes) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes), RequestMessage = request };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return Task.FromResult(response);
    }
}
