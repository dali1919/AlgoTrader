namespace AlgoTrader.Technical.ML;

public interface ITechnicalMlJobSource
{
    Task<TechnicalMlJob?> ReadAsync(CancellationToken cancellationToken);
}
