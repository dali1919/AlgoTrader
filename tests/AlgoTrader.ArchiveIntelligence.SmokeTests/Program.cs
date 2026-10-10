using System;
using System.Text;
using System.Threading.Tasks;
using AlgoTrader.HostV6;
using AlgoTrader.Prediction;

namespace AlgoTrader.ArchiveIntelligence.SmokeTests;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
        {
            var raw = "WARC/1.0\r\nWARC-Type: response\r\nContent-Length: 100\r\n\r\nHTTP/1.1 200 OK\r\nContent-Type: text/html\r\n\r\n<html><script>remove me</script><article>Military deployment near border</article></html>";
            var html = CommonCrawlWarcReader.ParseHtmlPayload(Encoding.UTF8.GetBytes(raw));
            var text = CommonCrawlWarcReader.ExtractReadableText(html, 1000);

            if (!text.Contains("Military deployment") || text.Contains("remove me"))
                throw new Exception("WARC extraction failed");

            var now = DateTimeOffset.Parse("2020-01-01T00:00:00Z");
            var docs = new[]
            {
                new ResearchDocument("a", "https://a.org/x", now, now, "Military deployment near border", "a.org"),
                new ResearchDocument("b", "https://b.org/x", now, now, "Military deployment near border", "b.org")
            };

            var clusters = SemanticEvidenceClustering.Cluster(docs, now);
            if (clusters.Length != 1 || !clusters[0].Corroborated)
                throw new Exception("Clustering failed");

            if (SemanticEvidenceClustering.Cluster(docs, now.AddDays(-1)).Length != 0)
                throw new Exception("Future document leak");

            Console.WriteLine("Archive intelligence smoke tests passed");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }
}
