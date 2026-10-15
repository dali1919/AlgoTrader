using System.Text;
using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace AlgoTrader.Infrastructure;

public sealed class PdfTextExtraction(PdfExtractionOptions? options = null, IPdfPageOcr? ocr = null)
{
    public async Task<(string Text, DocumentExtractionManifest Manifest)> ExtractAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        var profile = options ?? new PdfExtractionOptions();
        profile.Validate();
        using var document = PdfDocument.Open(bytes);
        var text = new StringBuilder();
        var pages = new List<DocumentExtractionPage>();
        long offset = 0;
        var truncated = document.NumberOfPages > profile.MaximumPages;
        for (var number = 1; number <= Math.Min(document.NumberOfPages, profile.MaximumPages); number++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pageText = "";
            var outcome = "text_extracted";
            var method = "native";
            try
            {
                var page = document.GetPage(number);
                pageText = ContentOrderTextExtractor.GetText(page);
                if (string.IsNullOrWhiteSpace(pageText) || page.GetImages().Any(image => !KnownPdfDecorations.IsRecognized(image)))
                {
                    if (string.IsNullOrWhiteSpace(pageText))
                    {
                        pageText = "";
                    }
                    var recognized = ocr is null ? null : await ocr.ExtractPageAsync(bytes, number, cancellationToken);
                    if (recognized is { Complete: true } && !string.IsNullOrWhiteSpace(recognized.Text) && recognized.EngineVersion == ocr!.Version)
                    {
                        pageText = recognized.Text;
                        outcome = "ocr_extracted";
                        method = "ocr";
                    }
                    else
                    {
                        outcome = "ocr_required";
                    }
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                pageText = "";
                outcome = "failed";
            }
            var size = Encoding.UTF8.GetByteCount(pageText);
            var separator = pages.Count == 0 ? 0 : 1;
            if (offset + separator + size > profile.MaximumTextBytes)
            {
                truncated = true;
                break;
            }
            if (separator != 0)
            {
                text.Append('\n');
                offset++;
            }
            pages.Add(new(number, outcome, offset, offset + size, ContentFingerprint.ComputeSha256Hex(pageText), method));
            text.Append(pageText);
            offset += size;
        }
        var configuration = ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(new
        {
            Profile = profile,
            Ocr = ocr?.Version ?? "none",
            Extractor = "pdf-full-v3",
            DecorationPolicy = KnownPdfDecorations.PolicyIdentity
        }));
        return (text.ToString(), new("pdf", true, document.NumberOfPages, pages.Count, pages.Count(page => page.Outcome == "failed"), pages.Count(page => page.Outcome == "ocr_required"), truncated, configuration, pages.ToArray()));
    }
}
