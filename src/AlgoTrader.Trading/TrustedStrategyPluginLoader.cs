using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Trading;

// Only load locally approved, trusted assemblies. AssemblyLoadContext is NOT a security sandbox.
public static class TrustedStrategyPluginLoader
{
    public static IReadOnlyList<string> Load(StrategyRegistry registry, string directory, IReadOnlyDictionary<string, string> approvedSha256)
    {
        var loaded = new List<string>();
        if (!Directory.Exists(directory))
        {
            return loaded;
        }

        foreach (var path in Directory.GetFiles(directory, "*.dll").OrderBy(x => x, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (!approvedSha256.TryGetValue(name, out var expected))
            {
                continue;
            }

            var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Unapproved plugin hash: {name}");
            }

            var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(path));
            foreach (var type in assembly.GetExportedTypes().Where(t => typeof(IPortfolioStrategy).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) is not null))
            {
                Func<IPortfolioStrategy> factory = () => (IPortfolioStrategy)Activator.CreateInstance(type)!;
                registry.Register(factory().Metadata.Id, factory);
                loaded.Add(factory().Metadata.Id);
            }
        }

        return loaded;
    }
}
