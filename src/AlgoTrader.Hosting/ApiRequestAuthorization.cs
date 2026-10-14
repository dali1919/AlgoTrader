using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Host;

/// <summary>
/// Validates the shared operator token used to protect API routes.
/// </summary>
public static class ApiRequestAuthorization
{
    public static bool IsAuthorized(string? configuredToken, string? suppliedToken)
    {
        if (string.IsNullOrEmpty(configuredToken) || string.IsNullOrEmpty(suppliedToken))
        {
            return false;
        }

        var expected = Encoding.UTF8.GetBytes(configuredToken);
        var supplied = Encoding.UTF8.GetBytes(suppliedToken);
        return CryptographicOperations.FixedTimeEquals(expected, supplied);
    }
}
