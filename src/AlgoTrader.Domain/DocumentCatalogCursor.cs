using System.Text;
using System.Text.Json;

namespace AlgoTrader.Domain;

public sealed record DocumentCatalogCursor(long AvailableTicks, string Scope, string VersionId, long AsOfTicks)
{
    public string Encode() => Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this)))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static DocumentCatalogCursor Decode(string token)
    {
        try
        {
            if (token.Length is < 1 or > 4096)
            {
                throw new ArgumentException("Invalid document catalog cursor");
            }
            var value = token.Replace('-', '+').Replace('_', '/');
            value = value.PadRight((value.Length + 3) / 4 * 4, '=');
            var cursor = JsonSerializer.Deserialize<DocumentCatalogCursor>(Convert.FromBase64String(value));
            if (cursor is null || cursor.Scope is not ("macro" or "news" or "equity")
                || string.IsNullOrWhiteSpace(cursor.VersionId) || cursor.VersionId.Length > 1024
                || cursor.AvailableTicks < 0 || cursor.AsOfTicks < cursor.AvailableTicks
                || cursor.AsOfTicks > DateTimeOffset.MaxValue.UtcTicks)
            {
                throw new ArgumentException("Invalid document catalog cursor");
            }
            return cursor;
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            throw new ArgumentException("Invalid document catalog cursor", exception);
        }
    }
}
