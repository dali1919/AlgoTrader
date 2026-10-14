using AlgoTrader.Persistence;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SpecialistDatabaseOptions
{
    public Dictionary<PersistenceDomain, string> Paths { get; } = new();

    public static SpecialistDatabaseOptions Create(string directory)
    {
        var options = new SpecialistDatabaseOptions();
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            options.Paths.Add(domain, Path.GetFullPath(Path.Combine(directory, domain.ToString().ToLowerInvariant() + ".db")));
        }
        return options;
    }

    public void Validate()
    {
        var paths = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            if (!Paths.TryGetValue(domain, out var path) || string.IsNullOrWhiteSpace(path) || path == ":memory:"
                || !paths.Add(CanonicalPath(path)))
            {
                throw new ArgumentException("Each specialist must have a distinct durable database path.");
            }
        }
    }

    public static string CanonicalPath(string path)
    {
        var file = new FileInfo(Path.GetFullPath(path));
        if (file.LinkTarget is not null)
        {
            return file.ResolveLinkTarget(true)?.FullName ?? file.FullName;
        }
        var parent = file.Directory;
        if (parent?.LinkTarget is not null)
        {
            return Path.Combine(parent.ResolveLinkTarget(true)?.FullName ?? parent.FullName, file.Name);
        }
        return file.FullName;
    }

    public string Connection(PersistenceDomain domain) => new SqliteConnectionStringBuilder
    {
        DataSource = Path.GetFullPath(Paths[domain]),
        ForeignKeys = true,
        DefaultTimeout = 30,
        Pooling = false
    }.ToString();
}
