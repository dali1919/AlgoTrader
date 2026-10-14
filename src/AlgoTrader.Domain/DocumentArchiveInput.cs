namespace AlgoTrader.Domain;

public sealed record DocumentArchiveInput(string ItemId, string AttemptId, DocumentFetchCapture Capture);
