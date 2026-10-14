namespace AlgoTrader.Domain;

public sealed record PdfOcrPageResult(string Text, bool Complete, string EngineVersion);
