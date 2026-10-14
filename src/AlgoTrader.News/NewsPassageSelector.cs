namespace AlgoTrader.News;

public static class NewsPassageSelector
{
    public static NewsPassage[] Select(string versionId, string hash, string fullText, int maximumPassages = 16, int passageCharacters = 4000) => throw new NotSupportedException("RED: bounded passage selection not implemented.");
}
