namespace AlgoTrader.News;

public static class NewsPassageSelector
{
    public const string Version = "evenly-spaced-utf16-passages-v1";

    public static NewsPassage[] Select(string versionId, string hash, string fullText, int maximumPassages = 16, int passageCharacters = 4000)
    {
        if (string.IsNullOrWhiteSpace(versionId) || hash.Length != 64 || !hash.All(Uri.IsHexDigit)
            || maximumPassages is < 1 or > 64 || passageCharacters is < 2 or > 8000 || string.IsNullOrWhiteSpace(fullText))
        {
            throw new ArgumentException("Invalid passage selection input.");
        }
        var count = Math.Min(maximumPassages, (int)Math.Ceiling(fullText.Length / (double)passageCharacters));
        var passages = new List<NewsPassage>();
        for (var index = 0; index < count; index++)
        {
            var start = count == 1 ? 0 : (int)((long)index * Math.Max(0, fullText.Length - passageCharacters) / (count - 1));
            if (start > 0 && char.IsLowSurrogate(fullText[start]) && char.IsHighSurrogate(fullText[start - 1]))
            {
                start++;
            }
            var end = Math.Min(fullText.Length, start + passageCharacters);
            if (end < fullText.Length && char.IsLowSurrogate(fullText[end]) && char.IsHighSurrogate(fullText[end - 1]))
            {
                end--;
            }
            passages.Add(new(versionId, hash, start, end - start, fullText.Substring(start, end - start)));
        }
        return passages.ToArray();
    }
}
