namespace AlgoTrader.Hosting;

public static class BusinessApplicationCatalog
{
    public static BusinessApplication GetApplication(IServiceCollection services) =>
        services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(BusinessApplicationSelection))
            ?.ImplementationInstance is BusinessApplicationSelection selection
            ? selection.Application
            : BusinessApplication.Composite;

    public static bool Includes(IServiceCollection services, BusinessApplication business)
    {
        var application = GetApplication(services);
        return application == BusinessApplication.Composite || application == business;
    }

    public static string[] ControllerAssemblies(BusinessApplication application) => application switch
    {
        BusinessApplication.Composite => ["AlgoTrader.Hosting", "AlgoTrader.Data.Endpoints", "AlgoTrader.Analysis.Endpoints", "AlgoTrader.Research.Endpoints", "AlgoTrader.Trading.Endpoints"],
        BusinessApplication.Data => ["AlgoTrader.Hosting", "AlgoTrader.Data.Endpoints"],
        BusinessApplication.Analysis => ["AlgoTrader.Hosting", "AlgoTrader.Analysis.Endpoints"],
        BusinessApplication.Research => ["AlgoTrader.Hosting", "AlgoTrader.Research.Endpoints"],
        BusinessApplication.Trading => ["AlgoTrader.Hosting", "AlgoTrader.Trading.Endpoints"],
        _ => throw new ArgumentOutOfRangeException(nameof(application))
    };
}
