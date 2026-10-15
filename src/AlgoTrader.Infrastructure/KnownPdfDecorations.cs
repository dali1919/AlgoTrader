using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UglyToad.PdfPig.Content;

namespace AlgoTrader.Infrastructure;

internal static class KnownPdfDecorations
{
    internal const string PolicyVersion = "fed-reviewed-decoration-v1";
    private static readonly HashSet<string> Fingerprints = new(StringComparer.Ordinal)
    {
        "3DFFA77B7CB8F9BBF5F620E1286281FA65AB28F658412987F41742CF70B48CA5",
        "6E976AF575BA4D0E92F9980F0B42B3B3E2FFC76F1B85858B7B826290869CD118",
        "8B7FD04BE0DCA223E30CD638506168C56FD372FB76EC7DA5CBA9D28F75D73475",
        "9FA627CF5765F6F86938F7060DBD30E2DF85E22E1D00D4B0C6B4A41CDE370C73",
        "C9DF55D0C54751FFC1318077C8DBCD8A8902D132F11F8176264303966162FAA5"
    };

    internal static string PolicyIdentity => PolicyVersion + "|" + string.Join("|", Fingerprints.Order(StringComparer.Ordinal));

    internal static bool IsRecognized(IPdfImage image) => GetFingerprint(image) is { } fingerprint && Fingerprints.Contains(fingerprint);

    internal static string? GetFingerprint(IPdfImage image, int depth = 0)
    {
        // Do not decode unbounded images merely to decide whether they need OCR.
        if (depth > 2 || image.WidthInSamples <= 0 || image.HeightInSamples <= 0
            || (long)image.WidthInSamples * image.HeightInSamples > 10_000_000)
        {
            return null;
        }
        var mask = image.MaskImage is null ? null : GetFingerprint(image.MaskImage, depth + 1);
        if (image.MaskImage is not null && mask is null)
        {
            return null;
        }
        image.TryGetPng(out var png);
        var identity = JsonSerializer.Serialize(new
        {
            image.WidthInSamples,
            image.HeightInSamples,
            image.BitsPerComponent,
            image.IsImageMask,
            ColorSpace = image.ColorSpaceDetails?.GetType().FullName,
            image.Decode,
            Format = png is null ? "encoded" : "png",
            Data = Convert.ToHexString(SHA256.HashData(png ?? image.RawBytes.ToArray())),
            Mask = mask
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }
}
