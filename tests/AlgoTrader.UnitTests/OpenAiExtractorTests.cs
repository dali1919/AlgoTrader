using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using AlgoTrader.Application;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using FluentAssertions;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public class OpenAiExtractorTests
{
    [Test]
    public async Task ExtractAsync_InvalidEvidence_ThrowsInvalidDataException()
    {
        var payloadObj = new
        {
            choices = new[] { new { finish_reason = "stop", message = new { content = JsonSerializer.Serialize(new { observations = new[] { new { evidence = "" } } }) } } },
            usage = new { prompt_tokens = 10, completion_tokens = 5 }
        };
        var payload = JsonSerializer.Serialize(payloadObj);

        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };

        using var client = new HttpClient(new MockHttpMessageHandler(response));
        var ai = new OpenAiExtractor(client, "test", "test", 1m, 1m);

        var source = new AlgoTrader.Domain.SourceDocument("id", "mission", "title", "https://example.org", "Rates increased", System.DateTimeOffset.UtcNow, "hash");

        await ai.Invoking(a => a.ExtractAsync(source, System.Threading.CancellationToken.None))
            .Should().ThrowAsync<System.IO.InvalidDataException>();
    }
}
