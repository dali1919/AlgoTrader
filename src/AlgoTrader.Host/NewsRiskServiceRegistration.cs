using AlgoTrader.Application;
using AlgoTrader.Application.Ports;
using AlgoTrader.Infrastructure;
using AlgoTrader.News;
using AlgoTrader.Risk;

namespace AlgoTrader.Host;

public static class NewsRiskServiceRegistration
{
    public static IServiceCollection AddNewsRiskAgents(this IServiceCollection services, string connectionString, IConfiguration configuration)
    {
        _ = connectionString;
        _ = configuration;
        throw new NotSupportedException("RED: manual specialist registration not implemented.");
    }
}
