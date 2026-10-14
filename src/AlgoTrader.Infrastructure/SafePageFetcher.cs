using AlgoTrader.DocumentProcessing;
using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using AlgoTrader.Application;
using AlgoTrader.Domain;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace AlgoTrader.Infrastructure;

public sealed class SafePageFetcher(HttpClient http, PdfTextExtraction? pdfExtraction = null) : IWebDocumentFetcher
{
    private const int MaximumHtmlResponseBytes = 10_000_000;
    private const int MaximumPdfResponseBytes = 128 * 1024 * 1024;

    private static readonly Regex NonContentBlocks = new(
        @"(?is)<!--.*?-->|<(script|style|nav|footer|header|aside|noscript|button)\b[^>]*>.*?</\1\s*>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));
    private static readonly Regex ParagraphBreaks = new(
        @"(?is)<\s*(?:br|/p|/h[1-6]|/li|/div|/section|/tr)\b[^>]*>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));
    private static readonly Regex Tags = new(
        @"(?is)<[^>]+>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));
    private static readonly Regex Whitespace = new(
        @"[ \t]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));
    private static readonly Regex Anchor = new(
        @"(?is)<a\b(?<attrs>[^>]*)>(?<label>.*?)</a\s*>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));
    private static readonly Regex Href = new(
        @"(?is)\bhref\s*=\s*(?:""(?<double>[^""]*)""|'(?<single>[^']*)'|(?<bare>[^\s>]+))",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));

    private static bool IsAllowedHost(Uri uri)
    {
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        var host = uri.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
        return host == "federalreserve.gov"
            || host.EndsWith(".federalreserve.gov", StringComparison.Ordinal)
            || host == "ecb.europa.eu"
            || host.EndsWith(".ecb.europa.eu", StringComparison.Ordinal)
            || host == "bls.gov"
            || host.EndsWith(".bls.gov", StringComparison.Ordinal)
            || host == "europa.eu"
            || host.EndsWith(".europa.eu", StringComparison.Ordinal);
    }

    private static bool Allowed(Uri uri)
    {
        return uri.Scheme == Uri.UriSchemeHttps
            && uri.Port == 443
            && IsAllowedHost(uri);
    }

    private static bool TryNormalizeRedirect(Uri baseUri, Uri? location, out Uri redirectUri)
    {
        redirectUri = baseUri;
        if (location is null || !Uri.TryCreate(baseUri, location, out var target) || !IsAllowedHost(target))
        {
            return false;
        }

        // A small set of older Fed archive links redirects to HTTP. Never make a clear-text
        // request: upgrade same-host/default-port HTTP redirects before following them.
        if (target.Scheme == Uri.UriSchemeHttp && target.Port == 80)
        {
            target = new UriBuilder(target)
            {
                Scheme = Uri.UriSchemeHttps,
                Port = 443,
                Host = target.DnsSafeHost.TrimEnd('.')
            }.Uri;
        }

        if (!Allowed(target))
        {
            return false;
        }

        redirectUri = target;
        return true;
    }

    public async Task<string?> FetchTextAsync(string url, CancellationToken cancellationToken)
    {
        var result = await FetchDocumentAsync(url, null, null, cancellationToken);
        return result.Success && !result.NotModified ? result.Text : null;
    }

    public async Task<WebDocumentFetchResult> FetchDocumentAsync(
        string url,
        string? entityTag,
        DateTimeOffset? lastModified,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Allowed(uri))
        {
            return Failure("DisallowedUrl");
        }

        HttpResponseMessage response;
        var responseUri = uri;
        for (var redirectCount = 0; ; redirectCount++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, responseUri);
            if (EntityTagHeaderValue.TryParse(entityTag, out var parsedEntityTag))
            {
                request.Headers.IfNoneMatch.Add(parsedEntityTag);
            }

            if (lastModified is not null)
            {
                request.Headers.IfModifiedSince = lastModified;
            }

            response = await http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            var isRedirect = response.StatusCode is HttpStatusCode.Moved
                or HttpStatusCode.Redirect
                or HttpStatusCode.RedirectMethod
                or HttpStatusCode.TemporaryRedirect
                or HttpStatusCode.PermanentRedirect;
            if (!isRedirect || response.Headers.Location is null)
            {
                break;
            }

            if (redirectCount >= 5
                || !TryNormalizeRedirect(responseUri, response.Headers.Location, out var redirectUri))
            {
                response.Dispose();
                return Failure(redirectCount >= 5 ? "TooManyRedirects" : "DisallowedRedirect");
            }

            response.Dispose();
            responseUri = redirectUri;
        }

        using var responseToDispose = response;
        var responseEntityTag = response.Headers.ETag?.ToString();
        var responseLastModified = response.Content.Headers.LastModified;
        var mediaType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();

        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return new(
                true, true, null, Array.Empty<WebDocumentLink>(),
                responseEntityTag ?? entityTag,
                responseLastModified ?? lastModified,
                mediaType, false, null, ResponseUrl: responseUri.AbsoluteUri, HttpStatus: 304);
        }

        if (!response.IsSuccessStatusCode)
        {
            return new(
                false, false, null, Array.Empty<WebDocumentLink>(),
                responseEntityTag, responseLastModified, mediaType, false,
                $"Http{(int)response.StatusCode}", ResponseUrl: responseUri.AbsoluteUri, HttpStatus: (int)response.StatusCode);
        }

        var isPdf = string.Equals(mediaType, "application/pdf", StringComparison.OrdinalIgnoreCase)
            || responseUri.AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        var maximumBytes = isPdf ? MaximumPdfResponseBytes : MaximumHtmlResponseBytes;
        if (response.Content.Headers.ContentLength is long contentLength
            && contentLength > maximumBytes)
        {
            return Failure("ResponseTooLarge", responseEntityTag, responseLastModified, mediaType) with
            {
                ResponseUrl = responseUri.AbsoluteUri,
                HttpStatus = (int)response.StatusCode
            };
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (memory.Length + read > maximumBytes)
            {
                return Failure("ResponseTooLarge", responseEntityTag, responseLastModified, mediaType) with
                {
                    RawBytes = memory.ToArray(),
                    ResponseUrl = responseUri.AbsoluteUri,
                    HttpStatus = (int)response.StatusCode
                };
            }

            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        var bytes = memory.ToArray();
        var rawComplete = response.StatusCode != HttpStatusCode.PartialContent
            && response.Content.Headers.ContentRange is null
            && (response.Content.Headers.ContentLength is not { } expectedLength || expectedLength == bytes.Length);
        if (isPdf)
        {
            var extraction = await ExtractPdfAsync(bytes, responseEntityTag, responseLastModified, mediaType, cancellationToken);
            return extraction with
            {
                RawBytes = bytes,
                RawComplete = rawComplete,
                IsPartial = extraction.IsPartial || !rawComplete,
                ExtractionManifest = extraction.ExtractionManifest is null ? null : extraction.ExtractionManifest with
                {
                    SourceCaptureComplete = rawComplete
                },
                ResponseUrl = responseUri.AbsoluteUri,
                HttpStatus = (int)response.StatusCode
            };
        }

        if (mediaType is not null
            && !mediaType.Contains("html", StringComparison.OrdinalIgnoreCase)
            && !mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
        {
            return Failure("UnsupportedMediaType", responseEntityTag, responseLastModified, mediaType) with
            {
                RawBytes = bytes,
                RawComplete = rawComplete,
                ResponseUrl = responseUri.AbsoluteUri,
                HttpStatus = (int)response.StatusCode
            };
        }

        var html = System.Text.Encoding.UTF8.GetString(bytes);
        html = NonContentBlocks.Replace(html, " ");

        var links = Array.Empty<WebDocumentLink>();
        if (IsFederalReserveHost(responseUri))
        {
            var article = ExtractFederalReserveArticle(html);
            links = ExtractLinks(article ?? html, uri);
            if (article is not null)
            {
                if (Regex.IsMatch(
                    uri.AbsolutePath,
                    @"/beigebook(?:19|20)\d{4}\.htm$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    var heading = ExtractFirstElement(html, "h1");
                    if (heading is not null
                        && !article.Contains(heading, StringComparison.OrdinalIgnoreCase))
                    {
                        article = $"{heading}\n{article}";
                    }
                }

                html = article;
            }
        }

        html = ParagraphBreaks.Replace(html, "\n");
        html = Tags.Replace(html, " ");
        html = WebUtility.HtmlDecode(html);

        var text = string.Join(
            "\n",
            html.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => Whitespace.Replace(line, " ").Trim())
                .Where(line => line.Length > 0));

        return new(
            true, false, text, links, responseEntityTag, responseLastModified,
            mediaType ?? "text/html", string.IsNullOrWhiteSpace(text) || !rawComplete, null, bytes, responseUri.AbsoluteUri,
            (int)response.StatusCode, rawComplete,
            new("html", rawComplete, null, null, 0, 0, false, ContentFingerprint.ComputeSha256Hex("safe-html-full-v1"), []));
    }

    private async Task<WebDocumentFetchResult> ExtractPdfAsync(byte[] bytes, string? entityTag,
        DateTimeOffset? lastModified, string? mediaType, CancellationToken cancellationToken)
    {
        try
        {
            var extraction = await (pdfExtraction ?? new PdfTextExtraction()).ExtractAsync(bytes, cancellationToken);
            var manifest = extraction.Manifest;
            var hasText = !string.IsNullOrWhiteSpace(extraction.Text);
            var partial = manifest.Truncated || manifest.FailedPages > 0 || manifest.OcrPendingPages > 0 || !hasText;
            var reasons = new List<string>();
            if (manifest.Truncated)
            {
                reasons.Add("PdfResourceLimit");
            }
            if (manifest.FailedPages > 0)
            {
                reasons.Add("PdfPageParse");
            }
            if (manifest.OcrPendingPages > 0)
            {
                reasons.Add("OcrRequired");
            }
            if (!hasText)
            {
                reasons.Add("NoExtractablePdfText");
            }
            return new(hasText, false, hasText ? extraction.Text : null, [], entityTag, lastModified, mediaType ?? "application/pdf",
                partial, reasons.Count == 0 ? null : string.Join(";", reasons), ExtractionManifest: manifest);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Failure($"PdfParse:{exception.GetType().Name}", entityTag, lastModified, mediaType ?? "application/pdf");
        }
    }

    private static WebDocumentLink[] ExtractLinks(string html, Uri baseUri)
    {
        var links = new List<WebDocumentLink>();
        foreach (Match anchor in Anchor.Matches(html))
        {
            var href = Href.Match(anchor.Groups["attrs"].Value);
            if (!href.Success)
            {
                continue;
            }

            var rawUrl = href.Groups["double"].Success
                ? href.Groups["double"].Value
                : href.Groups["single"].Success
                    ? href.Groups["single"].Value
                    : href.Groups["bare"].Value;
            var decodedUrl = WebUtility.HtmlDecode(rawUrl);
            if (!Uri.TryCreate(baseUri, decodedUrl, out var linkUri) || !Allowed(linkUri))
            {
                continue;
            }

            var label = WebUtility.HtmlDecode(Tags.Replace(anchor.Groups["label"].Value, " "))
                .Replace("\u00a0", " ", StringComparison.Ordinal)
                .Trim();
            linkUri = new UriBuilder(linkUri) { Fragment = string.Empty }.Uri;
            links.Add(new(linkUri.AbsoluteUri, label));
        }

        return links
            .DistinctBy(link => link.Url, StringComparer.OrdinalIgnoreCase)
            .Take(5_000)
            .ToArray();
    }

    private static WebDocumentFetchResult Failure(
        string error,
        string? entityTag = null,
        DateTimeOffset? lastModified = null,
        string? mediaType = null)
    {
        return new(
            false, false, null, Array.Empty<WebDocumentLink>(),
            entityTag, lastModified, mediaType, false, error);
    }

    private static bool IsFederalReserveHost(Uri uri)
    {
        var host = uri.DnsSafeHost;
        return string.Equals(host, "federalreserve.gov", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".federalreserve.gov", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ExtractFederalReserveArticle(string html)
    {
        return ExtractElementById(html, "div", "article")
            ?? ExtractElementById(html, "main", "main-content")
            ?? ExtractFirstElement(html, "main")
            ?? ExtractFirstElement(html, "article");
    }

    private static string? ExtractElementById(string html, string tagName, string id)
    {
        var escapedTag = Regex.Escape(tagName);
        var escapedId = Regex.Escape(id);
        var openingTag = Regex.Match(
            html,
            $@"<{escapedTag}\b(?=[^>]*\bid\s*=\s*[""']{escapedId}[""'])[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(2));

        return openingTag.Success
            ? ExtractBalancedElementContent(html, tagName, openingTag)
            : null;
    }

    private static string? ExtractFirstElement(string html, string tagName)
    {
        var openingTag = Regex.Match(
            html,
            $@"<{Regex.Escape(tagName)}\b[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(2));

        return openingTag.Success
            ? ExtractBalancedElementContent(html, tagName, openingTag)
            : null;
    }

    private static string? ExtractBalancedElementContent(string html, string tagName, Match openingTag)
    {
        var tokenRegex = new Regex(
            $@"</?{Regex.Escape(tagName)}\b[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(2));
        var depth = 1;
        var contentStart = openingTag.Index + openingTag.Length;

        foreach (Match token in tokenRegex.Matches(html, contentStart))
        {
            if (token.Value.StartsWith("</", StringComparison.Ordinal))
            {
                depth--;
                if (depth == 0)
                {
                    return html[contentStart..token.Index];
                }
            }
            else if (!Regex.IsMatch(token.Value, @"/\s*>$", RegexOptions.CultureInvariant))
            {
                depth++;
            }
        }

        return null;
    }
}

