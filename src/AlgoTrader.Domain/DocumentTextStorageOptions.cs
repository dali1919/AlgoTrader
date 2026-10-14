namespace AlgoTrader.Domain;

public sealed class DocumentTextStorageOptions
{
    public bool EnableExternalTextWrites
    {
        get; set;
    }
    public int ExternalTextThresholdBytes { get; set; } = 32 * 1024;
    public ContentStorageOptions Storage { get; set; } = new();

    public void Validate()
    {
        Storage.Validate();
        if (ExternalTextThresholdBytes < 1)
        {
            throw new ArgumentException("External text threshold must be positive.");
        }
    }
}
