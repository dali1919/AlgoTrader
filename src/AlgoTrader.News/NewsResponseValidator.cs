using System.Text.Json;

namespace AlgoTrader.News;

public static class NewsResponseValidator
{
    public static NewsFinding[] Parse(string json, NewsPassage[] passages)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 1_000_000 || passages.Length > 64)
            {
                throw new ArgumentException("Invalid news response bounds.");
            }
            using var document = JsonDocument.Parse(json);
            RequireFields(document.RootElement, ["findings"]);
            var rows = document.RootElement.GetProperty("findings");
            if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > 64)
            {
                throw new ArgumentException("Invalid findings array.");
            }
            var findings = new List<NewsFinding>();
            foreach (var row in rows.EnumerateArray())
            {
                RequireFields(row, ["eventType", "entities", "sentiment", "documentVersionId", "quote"]);
                var type = Text(row, "eventType", 100);
                var version = Text(row, "documentVersionId", 300);
                var quote = Text(row, "quote", 8000);
                var sentiment = row.GetProperty("sentiment").GetDouble();
                var entities = row.GetProperty("entities");
                if (!double.IsFinite(sentiment) || sentiment < -1 || sentiment > 1 || entities.ValueKind != JsonValueKind.Array || entities.GetArrayLength() > 32)
                {
                    throw new ArgumentException("Invalid sentiment or entity bounds.");
                }
                var names = entities.EnumerateArray().Select(entity => entity.GetString()).ToArray();
                if (names.Any(name => string.IsNullOrWhiteSpace(name) || name.Length > 200) || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
                {
                    throw new ArgumentException("Invalid or duplicate entities.");
                }
                var passage = passages.FirstOrDefault(value => value.DocumentVersionId == version && value.Text.Contains(quote, StringComparison.Ordinal));
                if (passage is null)
                {
                    throw new ArgumentException("Model quote is absent from the selected immutable passage.");
                }
                findings.Add(new(type, names.Select(name => name ?? "").ToArray(), sentiment, version, quote,
                    checked(passage.Start + passage.Text.IndexOf(quote, StringComparison.Ordinal)), quote.Length));
            }
            return findings.Distinct().ToArray();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            throw new ArgumentException("Malformed news model response.", exception);
        }
    }

    private static void RequireFields(JsonElement element, string[] fields)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Expected news response object.");
        }
        var actual = element.EnumerateObject().Select(property => property.Name).ToArray();
        if (actual.Length != fields.Length || !actual.OrderBy(value => value, StringComparer.Ordinal).SequenceEqual(fields.OrderBy(value => value, StringComparer.Ordinal)))
        {
            throw new ArgumentException("News response has missing, duplicate or unknown fields.");
        }
    }

    private static string Text(JsonElement row, string name, int maximum)
    {
        var value = row.GetProperty(name).GetString();
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximum)
        {
            throw new ArgumentException("Invalid news text field: " + name);
        }
        return value;
    }
}
