namespace AlgoTrader.Domain;

public static class TradingCalendarIntegrity
{
    public static void Validate(TradingCalendarSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (string.IsNullOrWhiteSpace(snapshot.Id) || string.IsNullOrWhiteSpace(snapshot.CalendarId)
            || string.IsNullOrWhiteSpace(snapshot.Source) || snapshot.From > snapshot.To
            || snapshot.Days is null || snapshot.Days.Length is < 1 or > 37000
            || snapshot.Days.Length != snapshot.To.DayNumber - snapshot.From.DayNumber + 1
            || snapshot.Days.Any(day => day is null || day.Date < snapshot.From || day.Date > snapshot.To)
            || snapshot.Days.Select(day => day.Date).Distinct().Count() != snapshot.Days.Length)
        {
            throw new ArgumentException("A reference calendar must explicitly describe every day in its declared window.");
        }

        if (snapshot.ReferenceSources is not null)
        {
            ReferenceSourceIntegrity.Validate(snapshot.ReferenceSources);
        }
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(snapshot.TimeZoneId);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            throw new ArgumentException("Invalid calendar time zone.", nameof(snapshot), exception);
        }

        foreach (var day in snapshot.Days)
        {
            var closed = day.OpenUtc is null && day.CloseUtc is null;
            if (closed && !string.IsNullOrWhiteSpace(day.ClosureReason))
            {
                continue;
            }

            if (day.OpenUtc is not { } open || day.CloseUtc is not { } close || open >= close
                || !string.IsNullOrEmpty(day.ClosureReason)
                || DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(open, zone).DateTime) != day.Date
                || DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(close, zone).DateTime) != day.Date)
            {
                throw new ArgumentException("Invalid same-day session or missing closure reason.");
            }
        }
    }
}
