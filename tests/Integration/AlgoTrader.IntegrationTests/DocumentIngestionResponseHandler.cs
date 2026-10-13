using System.Net;

namespace AlgoTrader.IntegrationTests;

internal sealed class DocumentIngestionResponseHandler(byte[] bytes) : HttpMessageHandler
{
    public int Requests { get; private set; }
    public byte[] Payload { get; set; } = bytes;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Payload) });
    }
}
