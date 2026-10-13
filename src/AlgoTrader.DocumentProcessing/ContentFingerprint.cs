using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.DocumentProcessing;

/// <summary>
/// Creates deterministic fingerprints for document-processing and idempotency decisions.
/// </summary>
public static class ContentFingerprint
{
    /// <summary>
    /// Returns the uppercase hexadecimal SHA-256 digest of the supplied UTF-8 text.
    /// </summary>
    public static string ComputeSha256Hex(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    /// <summary>
    /// Maps text deterministically to a bucket in the range [0, bucketCount).
    /// </summary>
    public static int GetBucket(string value, int bucketCount)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bucketCount);

        var firstDigestByte = SHA256.HashData(Encoding.UTF8.GetBytes(value))[0];
        return firstDigestByte * bucketCount / 256;
    }
}
