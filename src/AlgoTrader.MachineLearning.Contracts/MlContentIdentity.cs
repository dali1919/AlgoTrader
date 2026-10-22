using System.Security.Cryptography;
using System.Text.Json;

namespace AlgoTrader.MachineLearning;

public static class MlContentIdentity
{
    public static string Compute<T>(T content) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(content)));
}
