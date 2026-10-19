namespace AlgoTrader.Domain;

public static class ReferenceSourceIntegrity
{
    public const string PolicyVersion = "published-captured-reference-window-v1";

    public static void Validate(ReferenceSourceVintage[] sources)
    {
        if (sources is not { Length: > 0 and <= 64 }
            || sources.Any(source => source is null || string.IsNullOrWhiteSpace(source.VersionId) || source.VersionId.Length > 256
                || string.IsNullOrWhiteSpace(source.Publisher) || source.Publisher.Length > 256
                || !Uri.TryCreate(source.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || !string.IsNullOrEmpty(uri.UserInfo) || source.From > source.To
                || source.PublishedAtUtc == default || source.CapturedAtUtc < source.PublishedAtUtc
                || source.ContentSha256 is not { Length: 64 }
                || !source.ContentSha256.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f'))
            || sources.Select(source => source.VersionId).Distinct(StringComparer.Ordinal).Count() != sources.Length)
        {
            throw new ArgumentException("Reference sources require unique versions, publisher, HTTPS URL, SHA-256, valid window and chronological publication/capture instants.");
        }
    }

    public static ReferenceSourceVintage[]? Canonicalize(ReferenceSourceVintage[]? sources) => sources?
        .OrderBy(source => source.VersionId, StringComparer.Ordinal).Select(source => source with
        {
            PublishedAtUtc = source.PublishedAtUtc.ToUniversalTime(),
            CapturedAtUtc = source.CapturedAtUtc.ToUniversalTime()
        }).ToArray();

    public static void RequireEligible(ReferenceSourceVintage[]? sources, DateOnly from, DateOnly to,
        DateTimeOffset cutoff, DateTimeOffset knownBy)
    {
        if (sources is null || from > to)
        {
            throw new InvalidDataException("Qualified references require retained source evidence for the requested window.");
        }
        Validate(sources);
        var applicable = sources.Where(source => source.From <= to && source.To >= from).OrderBy(source => source.From).ToArray();
        // Reject any ineligible dependency, even if another source also covers the same dates.
        if (applicable.Any(source => source.PublishedAtUtc > cutoff || source.CapturedAtUtc > knownBy))
        {
            throw new InvalidDataException("Reference publication/capture is outside the declared knowledge window.");
        }
        var coveredUntil = from.DayNumber - 1;
        foreach (var source in applicable)
        {
            if (source.From.DayNumber > coveredUntil + 1)
            {
                break;
            }
            coveredUntil = Math.Max(coveredUntil, source.To.DayNumber);
        }
        if (coveredUntil < to.DayNumber)
        {
            throw new InvalidDataException("Independent reference evidence does not cover the complete requested window.");
        }
    }
}
