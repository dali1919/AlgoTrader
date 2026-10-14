using AlgoTrader.News;

namespace AlgoTrader.UnitTests;

[TestFixture]
public sealed class NewsEvidenceValidationTests
{
    private static readonly NewsPassage[] Passages = [new("document-v1", new string('A', 64), 20, 25, "Inflation fell in October.")];

    [Test]
    public void Parse_ExactQuote_ReturnsTraceableOffsets()
    {
        var json = """{"findings":[{"eventType":"inflation","entities":["October"],"sentiment":0.5,"documentVersionId":"document-v1","quote":"Inflation fell"}]}""";

        var findings = NewsResponseValidator.Parse(json, Passages);

        Assert.That(findings[0].Start, Is.EqualTo(20));
        Assert.That(findings[0].Length, Is.EqualTo(14));
        Assert.That(findings[0].Sentiment, Is.EqualTo(0.5));
    }

    [TestCase("{}")]
    [TestCase("{\"findings\":[],\"tools\":[\"send-order\"]}")]
    [TestCase("{\"findings\":[{\"eventType\":\"rates\",\"entities\":[],\"sentiment\":2,\"documentVersionId\":\"document-v1\",\"quote\":\"Inflation\"}]}")]
    [TestCase("{\"findings\":[{\"eventType\":\"rates\",\"entities\":[],\"sentiment\":0,\"documentVersionId\":\"document-v1\",\"quote\":\"invented quote\"}]}")]
    public void Parse_InvalidSchemaOrInventedEvidence_Rejects(string json)
    {
        Assert.Throws<ArgumentException>(() => NewsResponseValidator.Parse(json, Passages));
    }
}
