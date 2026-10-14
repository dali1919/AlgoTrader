using System.Globalization;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public static class GdeltDailyEventParser
{
    public static NativeNewsEvent Parse(string line, string captureId, DateTimeOffset observedAtUtc)
    {
        var fields = line.Split('\t');
        if (fields.Length != 58 || line.Length > 50000 || !long.TryParse(fields[0], out var eventId) || eventId < 1
            || !DateOnly.TryParseExact(fields[1], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var eventDate)
            || !DateOnly.TryParseExact(fields[56], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateAdded)
            || eventDate > dateAdded || dateAdded > DateOnly.FromDateTime(observedAtUtc.UtcDateTime)
            || !Uri.TryCreate(fields[57], UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http") || url.UserInfo.Length != 0)
        {
            throw new ArgumentException("Invalid 58-column GDELT daily event.");
        }
        var mentions = string.IsNullOrWhiteSpace(fields[31]) ? (int?)null : int.Parse(fields[31], CultureInfo.InvariantCulture);
        if (mentions < 0)
        {
            throw new ArgumentException("Invalid GDELT mention count.");
        }
        return new(ContentFingerprint.ComputeSha256Hex(line), fields[0], eventDate, dateAdded, fields[6], fields[16], fields[26],
            Number(fields[30]), mentions, Number(fields[34]), url.AbsoluteUri, line, captureId,
            new DateTimeOffset(dateAdded.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(1).AddTicks(-1), observedAtUtc.ToUniversalTime(), observedAtUtc.ToUniversalTime());
    }

    private static double? Number(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
        {
            throw new ArgumentException("Invalid GDELT numeric field.");
        }
        return number;
    }
}
