using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Persistence.News;

public interface INewsSourceStore : INewsEventReader
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveGdeltAsync(string rawLine, string captureId, CancellationToken cancellationToken);
}
