using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.News;

public static class NewsAgentConfiguration
{
    public const string AlgorithmVersion = "news-evidence-v1";
    public static string Hash(NewsAgentOptions options, string modelVersion) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new
        {
            Options = options,
            Model = modelVersion,
            Selector = NewsPassageSelector.Version
        }))));
}
