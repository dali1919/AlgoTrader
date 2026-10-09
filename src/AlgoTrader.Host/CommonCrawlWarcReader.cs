using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class CommonCrawlWarcReader(HttpClient http, string connection, ILogger<CommonCrawlWarcReader> logger)
{
    public async Task<CrawlExtractResult> ImportAsync(CrawlExtractRequest request, CancellationToken cancellationToken)
    {
        if (request.MaxCaptures is < 1 or > 200 || request.MaxTextCharacters is < 1000 or > 100000)
        {
            throw new ArgumentOutOfRangeException(nameof(request));
        }

        var captures = new List<CrawlCapture>();
        await using (var db = new SqliteConnection(connection))
        {
            await db.OpenAsync(cancellationToken);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT url,captured_at,crawl,digest,warc_file,offset,length FROM commoncrawl_captures ORDER BY captured_at LIMIT $n";
            cmd.Parameters.AddWithValue("$n", request.MaxCaptures);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                captures.Add(new(reader.GetString(0), DateTimeOffset.Parse(reader.GetString(1)), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetInt64(5), reader.GetInt64(6)));
            }
        }

        var errors = new List<string>();
        int imported = 0, skipped = 0;
        foreach (var c in captures)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (c.Offset < 0 || c.Length is < 1 or > 8_000_000 || c.Offset > long.MaxValue - c.Length || !Regex.IsMatch(c.WarcFile, @"^crawl-data/[a-zA-Z0-9_./-]+\.warc\.gz$") || c.WarcFile.Contains(".."))
                {
                    throw new InvalidDataException("Invalid WARC range or path");
                }

                var url = new Uri("https://data.commoncrawl.org/" + c.WarcFile);
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Range = new RangeHeaderValue(c.Offset, c.Offset + c.Length - 1);
                using var response = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.From != c.Offset || response.Content.Headers.ContentRange?.To != c.Offset + c.Length - 1)
                {
                    throw new InvalidDataException("Common Crawl did not honor byte range");
                }

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var bytes = new MemoryStream();
                var buffer = new byte[16384];
                int read;
                while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (bytes.Length + read > c.Length)
                    {
                        throw new InvalidDataException("WARC range exceeds limit");
                    }

                    await bytes.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                if (bytes.Length != c.Length)
                {
                    throw new InvalidDataException("Incomplete WARC range");
                }

                bytes.Position = 0;
                using var gzip = new GZipStream(bytes, CompressionMode.Decompress);
                using var expanded = new MemoryStream();
                while ((read = await gzip.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (expanded.Length + read > 12_000_000)
                    {
                        throw new InvalidDataException("Decompressed WARC too large");
                    }

                    await expanded.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                var raw = expanded.ToArray();
                var content = ParseHtmlPayload(raw);
                var text = ExtractReadableText(content, request.MaxTextCharacters);
                if (text.Length < 80)
                {
                    skipped++;
                    continue;
                }

                // Capture time is a conservative lower bound for when this snapshot is demonstrably available.
                var doc = new ResearchDocument("cc:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(c.Url + "|" + c.CapturedAt.ToString("O"))))[..32], c.Url, c.CapturedAt, c.CapturedAt, text, new Uri(c.Url).Host, false);
                await using var db = new SqliteConnection(connection);
                await db.OpenAsync(cancellationToken);
                await using var cmd = db.CreateCommand();
                cmd.CommandText = "INSERT OR IGNORE INTO historical_documents(id,provider,source_url,published_at,first_available_at,discovered_at,text,publisher,verified) VALUES($id,'commoncrawl-warc',$url,$at,$at,$now,$text,$publisher,0)";
                cmd.Parameters.AddWithValue("$id", doc.Id);
                cmd.Parameters.AddWithValue("$url", doc.Url);
                cmd.Parameters.AddWithValue("$at", doc.FirstSeenAt.ToString("O"));
                cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
                cmd.Parameters.AddWithValue("$text", doc.Text);
                cmd.Parameters.AddWithValue("$publisher", doc.Publisher);
                imported += await cmd.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "WARC extraction failed for {Url}", c.Url);
                errors.Add(c.Url + ": " + ex.GetType().Name);
            }
        }

        return new(captures.Count, imported, skipped, errors.ToArray());
    }

    public static string ParseHtmlPayload(byte[] raw)
    {
        var s = Encoding.UTF8.GetString(raw);
        if (!s.StartsWith("WARC/", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Not a WARC record");
        }

        var warcEnd = s.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (warcEnd < 0 || warcEnd > 20000 || !s[..warcEnd].Contains("WARC-Type: response", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Not a response record");
        }

        var httpStart = warcEnd + 4;
        var httpEnd = s.IndexOf("\r\n\r\n", httpStart, StringComparison.Ordinal);
        if (httpEnd < 0 || httpEnd - httpStart > 20000)
        {
            throw new InvalidDataException("Invalid HTTP headers");
        }

        var headers = s[httpStart..httpEnd];
        if (!Regex.IsMatch(headers, @"^HTTP/\S+ 200\b") || !Regex.IsMatch(headers, @"(?im)^content-type:\s*(text/html|application/xhtml\+xml)"))
        {
            throw new InvalidDataException("Not a successful HTML response");
        }

        if (Regex.IsMatch(headers, @"(?im)^content-encoding:\s*(gzip|br|deflate)"))
        {
            throw new InvalidDataException("Nested content encoding unsupported");
        }

        return s[(httpEnd + 4)..];
    }

    public static string ExtractReadableText(string html, int maxChars)
    {
        if (maxChars is < 1000 or > 100000)
        {
            throw new ArgumentOutOfRangeException(nameof(maxChars));
        }

        html = Regex.Replace(html, @"(?is)<(script|style|noscript|svg|nav|footer|header)[^>]*>.*?</\1>", " ", RegexOptions.None, TimeSpan.FromSeconds(2));
        html = Regex.Replace(html, @"(?is)<[^>]+>", " ", RegexOptions.None, TimeSpan.FromSeconds(2));
        html = WebUtility.HtmlDecode(html);
        html = Regex.Replace(html, @"\s+", " ", RegexOptions.None, TimeSpan.FromSeconds(2)).Trim();
        return html.Length > maxChars ? html[..maxChars] : html;
    }
}
