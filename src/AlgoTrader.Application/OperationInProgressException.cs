namespace AlgoTrader.Application;

public sealed class OperationInProgressException(string message) : InvalidOperationException(message)
{
}
