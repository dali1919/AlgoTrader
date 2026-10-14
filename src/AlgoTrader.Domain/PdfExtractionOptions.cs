namespace AlgoTrader.Domain;

public sealed class PdfExtractionOptions
{
    public int MaximumPages { get; set; } = 2000;
    public long MaximumTextBytes { get; set; } = 512L * 1024 * 1024;

    public void Validate()
    {
        if (MaximumPages is < 1 or > 100000 || MaximumTextBytes < 1)
        {
            throw new ArgumentException("Invalid PDF extraction resource profile.");
        }
    }
}
