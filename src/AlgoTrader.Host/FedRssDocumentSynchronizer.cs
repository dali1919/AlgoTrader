using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using AlgoTrader.Application;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class FedRssDocumentSynchronizer(
    HttpClient http,
    IWebDocumentFetcher documentFetcher,
    string connection,
    DataHubOptions options,
    ILogger<FedRssDocumentSynchronizer> log)
{
    private const int MaximumFeedBytes = 2_000_000;
    private const int MaximumDocumentCharacters = 12_000;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    public async Task<FedRssSyncReport> SynchronizeAsync(CancellationToken cancellationToken)
    {
        if (!await _syncGate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("Fed RSS synchronization already running");
        }

        var startedAt = DateTimeOffset.UtcNow;
        var discoveredItems = 0;
        var newDocuments = 0;
        var skippedItems = 0;
        var errors = new List<string>();

        try
        {
            options.Validate();

            foreach (var feed in options.FedRssFeeds.Take(10))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var items = await ReadFeedAsync(feed, cancellationToken);
                    discoveredItems += items.Count;

                    foreach (var item in items.Take(Math.Clamp(options.MaxFedRssItemsPerFeed, 1, 100)))
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        if (!TryNormalizeItem(item, out var normalized))
                        {
                            skippedItems++;
                            continue;
                        }

                        var id = CreateDocumentId(normalized);
                        if (await ExistsAsync(id, cancellationToken))
                        {
                            continue;
                        }

                        var documentText = await GetDocumentTextAsync(normalized, cancellationToken);
                        if (string.IsNullOrWhiteSpace(documentText))
                        {
                            skippedItems++;
                            continue;
                        }

                        newDocuments += await PersistAsync(id, normalized, documentText, cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    log.LogWarning(exception, "Fed RSS import failed for {Feed}", feed);
                    errors.Add($"{feed}: {exception.GetType().Name}");
                }
            }

            return new FedRssSyncReport(
                startedAt,
                DateTimeOffset.UtcNow,
                options.FedRssFeeds.Length,
                discoveredItems,
                newDocuments,
                skippedItems,
                errors.ToArray());
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task<IReadOnlyList<RssItem>> ReadFeedAsync(
        string feed,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(feed, UriKind.Absolute, out var feedUri)
            || feedUri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(feedUri.Host, "www.federalreserve.gov", StringComparison.OrdinalIgnoreCase)
            || !feedUri.AbsolutePath.StartsWith("/feeds/", StringComparison.OrdinalIgnoreCase)
            || !feedUri.AbsolutePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only official Federal Reserve RSS feed URLs are allowed");
        }

        using var response = await http.GetAsync(
            feedUri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is > MaximumFeedBytes)
        {
            throw new InvalidDataException("Fed RSS response exceeds the size limit");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var boundedContent = new MemoryStream();
        var buffer = new byte[8192];
        int bytesRead;
        while ((bytesRead = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (boundedContent.Length + bytesRead > MaximumFeedBytes)
            {
                throw new InvalidDataException("Fed RSS response exceeds the size limit");
            }

            await boundedContent.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
        }

        boundedContent.Position = 0;
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumFeedBytes
        };

        using var xmlReader = XmlReader.Create(boundedContent, settings);
        var document = XDocument.Load(xmlReader);
        return document
            .Descendants()
            .Where(element => element.Name.LocalName is "item" or "entry")
            .Select(ParseItem)
            .ToArray();
    }

    private static RssItem ParseItem(XElement element)
    {
        var linkElement = element.Elements().FirstOrDefault(child => child.Name.LocalName == "link");
        var link = linkElement?.Attribute("href")?.Value
            ?? linkElement?.Value
            ?? string.Empty;

        return new RssItem(
            ReadChild(element, "title"),
            link.Trim(),
            ReadChild(element, "description", "summary", "content"),
            ReadChild(element, "pubDate", "published", "updated", "date"));
    }

    private static string ReadChild(XElement element, params string[] names)
    {
        foreach (var name in names)
        {
            var child = element.Elements().FirstOrDefault(candidate =>
                string.Equals(candidate.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));
            if (child is not null)
            {
                return child.Value.Trim();
            }
        }

        return string.Empty;
    }

    private static bool TryNormalizeItem(RssItem item, out NormalizedItem normalized)
    {
        normalized = default!;

        if (!Uri.TryCreate(item.Link, UriKind.Absolute, out var sourceUri)
            || sourceUri.Scheme != Uri.UriSchemeHttps
            || sourceUri.Port != 443
            || !string.IsNullOrEmpty(sourceUri.UserInfo)
            || !(string.Equals(sourceUri.Host, "federalreserve.gov", StringComparison.OrdinalIgnoreCase)
                || sourceUri.Host.EndsWith(".federalreserve.gov", StringComparison.OrdinalIgnoreCase))
            || string.IsNullOrWhiteSpace(item.Title)
            || !DateTimeOffset.TryParse(
                item.Published,
                Invariant,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var publishedAt))
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        if (publishedAt > now.AddMinutes(5))
        {
            return false;
        }

        var description = StripMarkup(item.Description);
        normalized = new NormalizedItem(
            sourceUri.AbsoluteUri,
            item.Title,
            description,
            publishedAt,
            now);
        return true;
    }

    private async Task<string> GetDocumentTextAsync(
        NormalizedItem item,
        CancellationToken cancellationToken)
    {
        var pageText = await documentFetcher.FetchTextAsync(item.SourceUrl, cancellationToken);
        var text = string.IsNullOrWhiteSpace(pageText)
            ? $"{item.Title}. {item.Description}".Trim()
            : pageText.Trim();

        return text.Length > MaximumDocumentCharacters
            ? text[..MaximumDocumentCharacters]
            : text;
    }

    private async Task<bool> ExistsAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT 1 FROM historical_documents WHERE id = $id LIMIT 1";
        command.Parameters.AddWithValue("$id", id);
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private async Task<int> PersistAsync(
        string id,
        NormalizedItem item,
        string text,
        CancellationToken cancellationToken)
    {
        var collectedAt = DateTimeOffset.UtcNow;
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO historical_documents(
                id, provider, source_url, published_at, first_available_at,
                discovered_at, text, publisher, verified)
            VALUES(
                $id, 'fed-rss', $url, $published, $available,
                $discovered, $text, 'Board of Governors of the Federal Reserve System', 0);
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$url", item.SourceUrl);
        command.Parameters.AddWithValue("$published", item.PublishedAt.ToUniversalTime().ToString("O", Invariant));
        command.Parameters.AddWithValue("$available", collectedAt.ToString("O", Invariant));
        command.Parameters.AddWithValue("$discovered", collectedAt.ToString("O", Invariant));
        command.Parameters.AddWithValue("$text", text);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string CreateDocumentId(NormalizedItem item)
    {
        var identity = string.Join(
            "\n",
            item.SourceUrl,
            item.PublishedAt.ToUniversalTime().ToString("O", Invariant),
            item.Title,
            item.Description);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return "fed-rss:" + digest;
    }

    private static string StripMarkup(string value)
    {
        var decoded = WebUtility.HtmlDecode(value);
        var text = new StringBuilder(decoded.Length);
        var insideTag = false;

        foreach (var character in decoded)
        {
            if (character == '<')
            {
                insideTag = true;
                text.Append(' ');
            }
            else if (character == '>')
            {
                insideTag = false;
            }
            else if (!insideTag)
            {
                text.Append(character);
            }
        }

        return string.Join(' ', text.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private sealed record RssItem(string Title, string Link, string Description, string Published);

    private sealed record NormalizedItem(
        string SourceUrl,
        string Title,
        string Description,
        DateTimeOffset PublishedAt);
}

public sealed record FedRssSyncReport(
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    int FeedsChecked,
    int DiscoveredItems,
    int NewDocuments,
    int SkippedItems,
    string[] Errors);
