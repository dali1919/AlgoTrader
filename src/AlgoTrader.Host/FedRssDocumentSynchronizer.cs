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
        var refreshedDocuments = 0;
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
                        var existing = await FindExistingAsync(id, normalized.SourceUrl, cancellationToken);
                        if (existing is not null && !NeedsRefresh(existing.Text))
                        {
                            continue;
                        }

                        var documentText = await GetDocumentTextAsync(normalized, cancellationToken);
                        if (string.IsNullOrWhiteSpace(documentText))
                        {
                            skippedItems++;
                            continue;
                        }

                        var persisted = await PersistAsync(
                            existing?.Id ?? id,
                            normalized,
                            documentText,
                            cancellationToken);
                        if (existing is null)
                        {
                            newDocuments += persisted;
                        }
                        else
                        {
                            refreshedDocuments += persisted;
                        }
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

            log.LogInformation(
                "Fed RSS sync finished. Feeds={Feeds}, Discovered={Discovered}, Inserted={Inserted}, Refreshed={Refreshed}, Skipped={Skipped}",
                options.FedRssFeeds.Length,
                discoveredItems,
                newDocuments,
                refreshedDocuments,
                skippedItems);

            return new FedRssSyncReport(
                startedAt,
                DateTimeOffset.UtcNow,
                options.FedRssFeeds.Length,
                discoveredItems,
                newDocuments,
                refreshedDocuments,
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
            publishedAt);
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

        return CleanFedText(text, item.Title);
    }

    private async Task<ExistingDocument?> FindExistingAsync(
        string id,
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT id, text
            FROM historical_documents
            WHERE id = $id OR (provider = 'fed-rss' AND source_url = $url)
            ORDER BY CASE WHEN id = $id THEN 0 ELSE 1 END
            LIMIT 1
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$url", sourceUrl);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new ExistingDocument(reader.GetString(0), reader.GetString(1))
            : null;
    }

    private static bool NeedsRefresh(string text)
    {
        return text.Length == 11_999
            || text.Contains("Skip to main content", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Stay Connected", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Submit Search Button", StringComparison.OrdinalIgnoreCase);
    }

    private static string CleanFedText(string value, string title)
    {
        const string javascriptNotice = "Please enable JavaScript if it is disabled in your browser or access the information through the links provided below.";
        var text = value;
        var noticeIndex = text.IndexOf(javascriptNotice, StringComparison.OrdinalIgnoreCase);
        if (noticeIndex >= 0)
        {
            text = $"{title}\n{text[(noticeIndex + javascriptNotice.Length)..]}";
        }

        text = text.Replace("Share --> --> --> --> --> -->", " ", StringComparison.OrdinalIgnoreCase)
            .Replace("-->", " ", StringComparison.Ordinal)
            .Replace("Watch Live", " ", StringComparison.OrdinalIgnoreCase);
        return string.Join(
            "\n",
            text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
                .Where(line => line.Length > 0));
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
            INSERT INTO historical_documents(
                id, provider, source_url, published_at, first_available_at,
                discovered_at, text, publisher, verified)
            VALUES(
                $id, 'fed-rss', $url, $published, $available,
                $discovered, $text, 'Board of Governors of the Federal Reserve System', 0)
            ON CONFLICT(id) DO UPDATE SET text = excluded.text;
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
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.SourceUrl)));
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

    private sealed record ExistingDocument(string Id, string Text);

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
    int RefreshedDocuments,
    int SkippedItems,
    string[] Errors);
