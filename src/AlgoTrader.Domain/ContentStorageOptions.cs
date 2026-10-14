namespace AlgoTrader.Domain;

public sealed class ContentStorageOptions
{
    public int PartBytes { get; set; } = 4 * 1024 * 1024;
    public long MaximumDecodedBytes { get; set; } = 1024L * 1024 * 1024;
    public long MaximumMaterializedBytes { get; set; } = 64L * 1024 * 1024;

    public void Validate()
    {
        if (PartBytes is < 1 or > 4 * 1024 * 1024 || MaximumDecodedBytes < PartBytes
            || MaximumMaterializedBytes < 1 || MaximumMaterializedBytes > int.MaxValue)
        {
            throw new ArgumentException("Invalid content storage limits.");
        }
    }
}
