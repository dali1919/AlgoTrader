namespace AlgoTrader.Domain;

public sealed class ContentStorageOptions
{
    public int MaximumStoredBytes { get; set; } = 128 * 1024 * 1024;
    public long MaximumDecodedBytes { get; set; } = 512L * 1024 * 1024;
    public long MaximumMaterializedBytes { get; set; } = 64L * 1024 * 1024;

    public void Validate()
    {
        if (MaximumStoredBytes < 1 || MaximumDecodedBytes < 1
            || MaximumMaterializedBytes < 1 || MaximumMaterializedBytes > int.MaxValue)
        {
            throw new ArgumentException("Invalid content storage limits.");
        }
    }
}
