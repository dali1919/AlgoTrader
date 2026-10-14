using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.UnitTests;

public sealed class PdfFixtureOcr(string version, PdfOcrPageResult result, bool fail = false) : IPdfPageOcr
{
    public string Version => version;
    public Task<PdfOcrPageResult?> ExtractPageAsync(byte[] pdfBytes, int pageNumber, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (fail)
        {
            throw new InvalidOperationException("Fixture OCR failure");
        }
        return Task.FromResult<PdfOcrPageResult?>(result);
    }
}
