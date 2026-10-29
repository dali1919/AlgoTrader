namespace AlgoTrader.MachineLearning;

public sealed record MlInferenceRecord(string EngineId, string RequestId, string RequestSha256,
    DateTimeOffset RecordedAt, string PayloadJson)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(EngineId) || string.IsNullOrWhiteSpace(RequestId) || RequestId.Length > 128
            || RequestId.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_'))
            || RequestSha256 is not { Length: 64 } || !RequestSha256.All(Uri.IsHexDigit)
            || string.IsNullOrWhiteSpace(PayloadJson) || PayloadJson.Length > 32000000)
        {
            throw new ArgumentException("A bounded inference payload, safe request ID and request hash are required.");
        }
    }
}
