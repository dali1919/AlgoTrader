using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IPdfPageOcr
{
    string Version
    {
        get;
    }
    Task<PdfOcrPageResult?> ExtractPageAsync(byte[] pdf, int pageNumber, CancellationToken cancellationToken);
}
