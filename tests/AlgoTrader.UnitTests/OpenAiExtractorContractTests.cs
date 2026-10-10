using AlgoTrader.Infrastructure;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class OpenAiExtractorContractTests
{
    private const string Source = "The central bank raised rates by 25 basis points.";

    [Test]
    public void Validate_AcceptsExactEvidenceAndSupportedEnums()
    {
        var json = """
        {
          "observations": [
            {
              "topic": "interest_rates",
              "direction": "up",
              "evidence": "The central bank raised rates by 25 basis points.",
              "status": "reported",
              "interpretation": "Policy became tighter."
            }
          ]
        }
        """;

        Assert.DoesNotThrow(() => OpenAiExtractor.Validate(json, Source));
    }

    [Test]
    public void Validate_RejectsEvidenceNotPresentInSource()
    {
        const string json = """{"observations":[{"topic":"rates","direction":"up","evidence":"The bank cut rates","status":"reported","interpretation":"Tighter policy"}]}""";

        Assert.Throws<InvalidDataException>(() => OpenAiExtractor.Validate(json, Source));
    }

    [TestCase("sideways")]
    [TestCase("")]
    public void Validate_RejectsUnsupportedDirection(string direction)
    {
        var json = Observation(direction, "reported");

        Assert.Throws<InvalidDataException>(() => OpenAiExtractor.Validate(json, Source));
    }

    [TestCase("unverified")]
    [TestCase("")]
    public void Validate_RejectsUnsupportedStatus(string status)
    {
        var json = Observation("up", status);

        Assert.Throws<InvalidDataException>(() => OpenAiExtractor.Validate(json, Source));
    }

    [Test]
    public void Validate_RejectsMoreThanEightObservations()
    {
        var observation = """{"topic":"rates","direction":"up","evidence":"The central bank raised rates by 25 basis points.","status":"reported","interpretation":"Policy became tighter."}""";
        var observations = string.Join(",", Enumerable.Repeat(observation, 9));
        var json = "{\"observations\":[" + observations + "]}";

        Assert.Throws<InvalidDataException>(() => OpenAiExtractor.Validate(json, Source));
    }

    [Test]
    public void MaximumCostUsd_IsPositiveAndGrowsWithDocumentSize()
    {
        using var client = new HttpClient();
        var extractor = new OpenAiExtractor(client, "test", "test-model", 1m, 2m);
        var shortDocument = new AlgoTrader.Domain.SourceDocument("a", "m", "t", "https://example.org", "short", DateTimeOffset.UtcNow, "");
        var longDocument = shortDocument with { Text = new string('x', 5000) };

        Assert.That(extractor.MaximumCostUsd(shortDocument), Is.GreaterThan(0));
        Assert.That(extractor.MaximumCostUsd(longDocument), Is.GreaterThan(extractor.MaximumCostUsd(shortDocument)));
    }

    private static string Observation(string direction, string status) =>
        "{\"observations\":[{\"topic\":\"rates\",\"direction\":\"" + direction +
        "\",\"evidence\":\"The central bank raised rates by 25 basis points.\",\"status\":\"" +
        status + "\",\"interpretation\":\"Policy became tighter.\"}]}";
}