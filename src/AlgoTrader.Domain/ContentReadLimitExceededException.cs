namespace AlgoTrader.Domain;

public sealed class ContentReadLimitExceededException(string message) : InvalidOperationException(message);
