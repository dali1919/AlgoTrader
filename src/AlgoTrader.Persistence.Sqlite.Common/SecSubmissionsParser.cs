using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public static class SecSubmissionsParser
{
    public static SecFilingDescriptor[] Parse(string json, string cik, int maximumReports = 3)
    {
        if (!Regex.IsMatch(cik, "^[0-9]{10}$") || maximumReports is < 1 or > 25)
        {
            throw new ArgumentException("Invalid SEC submissions scope.");
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var returnedCik = root.GetProperty("cik").ToString().PadLeft(10, '0');
            if (returnedCik != cik)
            {
                throw new ArgumentException("SEC submissions belong to another issuer.");
            }
            var recent = root.GetProperty("filings").GetProperty("recent");
            var accessions = recent.GetProperty("accessionNumber");
            var forms = recent.GetProperty("form");
            var dates = recent.GetProperty("filingDate");
            var primary = recent.GetProperty("primaryDocument");
            var count = accessions.GetArrayLength();
            if (count > 10000 || forms.GetArrayLength() != count || dates.GetArrayLength() != count || primary.GetArrayLength() != count)
            {
                throw new ArgumentException("SEC submission arrays are misaligned.");
            }
            var hasAcceptance = recent.TryGetProperty("acceptanceDateTime", out var acceptance);
            var hasPeriod = recent.TryGetProperty("reportDate", out var periods);
            if (hasAcceptance && acceptance.GetArrayLength() != count || hasPeriod && periods.GetArrayLength() != count)
            {
                throw new ArgumentException("SEC publication arrays are misaligned.");
            }
            var reports = new List<SecFilingDescriptor>();
            for (var index = 0; index < count; index++)
            {
                var form = forms[index].GetString() ?? "";
                if (form is not ("10-K" or "10-K/A" or "10-Q" or "10-Q/A" or "20-F" or "20-F/A" or "40-F" or "40-F/A"))
                {
                    continue;
                }
                var accession = accessions[index].GetString() ?? "";
                var file = primary[index].GetString() ?? "";
                if (!Regex.IsMatch(accession, "^[0-9]{10}-[0-9]{2}-[0-9]{6}$") || !Regex.IsMatch(file, "^[A-Za-z0-9_.-]{1,200}$") || file.Contains("..", StringComparison.Ordinal))
                {
                    throw new ArgumentException("Invalid SEC archive document identity.");
                }
                var filedDate = DateOnly.ParseExact(dates[index].GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var published = new DateTimeOffset(filedDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(1).AddTicks(-1);
                var basis = "sec-filed-date-end-of-day";
                if (hasAcceptance && !string.IsNullOrWhiteSpace(acceptance[index].GetString()))
                {
                    var value = acceptance[index].GetString()!;
                    if (!value.EndsWith('Z') && !Regex.IsMatch(value, "[+-][0-9]{2}:[0-9]{2}$"))
                    {
                        throw new ArgumentException("SEC acceptance timestamp has no proven UTC offset.");
                    }
                    published = DateTimeOffset.Parse(value, CultureInfo.InvariantCulture).ToUniversalTime();
                    basis = "sec-acceptance";
                }
                var period = hasPeriod && !string.IsNullOrWhiteSpace(periods[index].GetString())
                    ? DateOnly.ParseExact(periods[index].GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture) : (DateOnly?)null;
                if (period > DateOnly.FromDateTime(published.UtcDateTime))
                {
                    throw new ArgumentException("Fiscal period ends after filing publication.");
                }
                var url = "https://www.sec.gov/Archives/edgar/data/" + long.Parse(cik, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
                    + "/" + accession.Replace("-", "", StringComparison.Ordinal) + "/" + file;
                reports.Add(new(cik, accession, form, url, published, period, basis));
            }
            return reports.OrderByDescending(report => report.PublishedAtUtc).ThenBy(report => report.Accession, StringComparer.Ordinal).Take(maximumReports).ToArray();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException or KeyNotFoundException or OverflowException)
        {
            throw new ArgumentException("Invalid SEC submissions payload.", exception);
        }
    }
}
