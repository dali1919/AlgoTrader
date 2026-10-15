using AlgoTrader.Equity;
using AlgoTrader.Infrastructure;
using AlgoTrader.Macro;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AlgoTrader.Host;

public static class MacroEquityServiceRegistration
{
    public static IServiceCollection AddMacroEquityAnalysis(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new MacroEquityExecutionOptions(configuration.GetValue<bool>("Agents:Macro:Enabled"),
            configuration.GetValue<bool>("Agents:Equity:Enabled")));
        services.TryAddSingleton<IMacroEvidenceReader, NativeMacroEvidenceReader>();
        services.TryAddSingleton<IEquityEvidenceReader, NativeEquityEvidenceReader>();
        services.AddSingleton<IMacroAgent, DeterministicMacroAgent>();
        services.AddSingleton<IEquityAgent, DeterministicEquityAgent>();
        services.AddSingleton<MacroEquityAnalysisRunner>();
        return services;
    }
}
