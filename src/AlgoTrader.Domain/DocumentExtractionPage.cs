namespace AlgoTrader.Domain;

public sealed record DocumentExtractionPage(int Number, string Outcome, long StartUtf8Offset, long EndUtf8Offset, string ContentHash, string Method);
