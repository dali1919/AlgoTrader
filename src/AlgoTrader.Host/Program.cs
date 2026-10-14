using AlgoTrader.Hosting;

namespace AlgoTrader.Host;

internal static class Program
{
    private static Task<int> Main(string[] args) => BusinessApplicationRunner.RunAsync(args, BusinessApplication.Composite);
}
