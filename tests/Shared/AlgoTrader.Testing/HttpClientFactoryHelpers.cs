using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.Testing;

public static class HttpClientFactoryHelpers
{
    public static IServiceCollection AddMockHttpClient(this IServiceCollection services, HttpMessageHandler handler)
    {
        services.AddHttpClient("mock").ConfigurePrimaryHttpMessageHandler(() => handler);
        return services;
    }
}
