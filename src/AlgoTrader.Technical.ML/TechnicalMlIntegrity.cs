using System.Security.Cryptography;
using System.Text.Json;

namespace AlgoTrader.Technical.ML;

public static class TechnicalMlIntegrity
{
    public static string Compute(TechnicalMlModel model) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(model with
        {
            Id = string.Empty
        })));
}
