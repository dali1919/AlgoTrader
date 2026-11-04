using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace JointAdmission;

public static class BoundEvidence
{
    public static byte[] Read(string root, EvidenceSource source)
    {
        var directory = System.IO.Path.GetFullPath(root) + System.IO.Path.DirectorySeparatorChar;
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, source.Path));
        if (System.IO.Path.IsPathRooted(source.Path) || !path.StartsWith(directory, StringComparison.Ordinal)
            || source.Sha256.Length != 64 || !source.Sha256.All(Uri.IsHexDigit)
            || new FileInfo(path).Length > 64 * 1024 * 1024)
        {
            throw new InvalidDataException("A bounded relative evidence path and SHA-256 are required.");
        }
        var bytes = File.ReadAllBytes(path);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(source.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Retained evidence bytes differ from the reviewed hash.");
        }
        var text = WebUtility.HtmlDecode(Regex.Replace(Encoding.UTF8.GetString(bytes), "<[^>]+>", " "));
        text = Regex.Replace(text, @"\s+", " ");
        if (source.RequiredText.Any(value => string.IsNullOrWhiteSpace(value) || !text.Contains(value, StringComparison.Ordinal)))
        {
            throw new InvalidDataException("The reviewed documentary quotation is absent from its exact source.");
        }
        return bytes;
    }
}
