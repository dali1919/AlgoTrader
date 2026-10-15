using System.Xml.Linq;
using NUnit.Framework;

namespace AlgoTrader.ArchitectureTests;

public sealed class ProjectDependencyTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();

    [Test]
    public void Domain_DoesNotDependOnOuterLayers()
    {
        var references = GetProjectReferences("src/AlgoTrader.Domain/AlgoTrader.Domain.csproj");

        Assert.That(references, Is.Empty);
    }

    [Test]
    public void Application_DoesNotDependOnInfrastructureOrHost()
    {
        var references = GetProjectReferences("src/AlgoTrader.Application/AlgoTrader.Application.csproj");

        Assert.That(references, Does.Contain("../AlgoTrader.Domain/AlgoTrader.Domain.csproj"));
        Assert.That(references, Does.Contain("../AlgoTrader.DocumentProcessing/AlgoTrader.DocumentProcessing.csproj"));
        Assert.That(references, Does.Not.Contain("../AlgoTrader.Infrastructure/AlgoTrader.Infrastructure.csproj"));
        Assert.That(references, Does.Not.Contain("../AlgoTrader.Host/AlgoTrader.Host.csproj"));
    }

    [Test]
    public void HistoricalIntelligence_DoesNotDependOnSqliteProvider()
    {
        var projectPath = Path.Combine(
            RepositoryRoot,
            "src/AlgoTrader.HistoricalIntelligence/AlgoTrader.HistoricalIntelligence.csproj");
        var project = XDocument.Load(projectPath);
        var packageReferences = project
            .Descendants("PackageReference")
            .Select(reference => (string?)reference.Attribute("Include"))
            .Where(include => include is not null)
            .ToArray();

        Assert.That(packageReferences, Does.Not.Contain("Microsoft.Data.Sqlite"));
    }

    [Test]
    public void Infrastructure_DoesNotDependOnHost()
    {
        var references = GetProjectReferences("src/AlgoTrader.Infrastructure/AlgoTrader.Infrastructure.csproj");

        Assert.That(references, Does.Not.Contain("../AlgoTrader.Host/AlgoTrader.Host.csproj"));
    }

    [TestCase("Macro")]
    [TestCase("Equity")]
    [TestCase("News")]
    [TestCase("Risk")]
    [TestCase("Aggregation")]
    public void SpecializedModule_IsIsolatedFromProvidersStorageAndOtherModules(string module)
    {
        var path = Path.Combine(RepositoryRoot, $"src/AlgoTrader.{module}/AlgoTrader.{module}.csproj");

        Assert.That(File.Exists(path), Is.True, "Each specialist has an independent library.");
        var project = XDocument.Load(path);
        Assert.That(project.Descendants("PackageReference"), Is.Empty);
        var references = GetProjectReferences($"src/AlgoTrader.{module}/AlgoTrader.{module}.csproj");
        Assert.That(references.All(reference => reference.Contains("AlgoTrader.Domain/") || reference.Contains("AlgoTrader.Application/")), Is.True);
    }

    private static string[] GetProjectReferences(string relativePath)
    {
        var projectPath = Path.Combine(RepositoryRoot, relativePath);
        var project = XDocument.Load(projectPath);

        return project
            .Descendants("ProjectReference")
            .Select(reference => (string?)reference.Attribute("Include"))
            .Where(include => include is not null)
            .Select(include => include!.Replace('\\', '/'))
            .ToArray();
    }

    [Test]
    public void Infrastructure_HasNoStorageProviderDependenciesOrImplementations()
    {
        var directory = Path.Combine(RepositoryRoot, "src", "AlgoTrader.Infrastructure");
        var project = XDocument.Load(Path.Combine(directory, "AlgoTrader.Infrastructure.csproj"));

        Assert.That(project.Descendants("PackageReference").Select(reference => (string?)reference.Attribute("Include")),
            Has.None.Contains("Sqlite"));
        Assert.That(GetProjectReferences("src/AlgoTrader.Infrastructure/AlgoTrader.Infrastructure.csproj"),
            Has.None.Contains(".Sqlite"));
        var sources = Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Select(File.ReadAllText).ToArray();
        Assert.That(sources, Has.None.Contains("Microsoft.Data.Sqlite"));
        Assert.That(sources, Has.None.Contains("Microsoft.EntityFrameworkCore"));
    }

    [TestCase("Common")]
    [TestCase("Macro")]
    [TestCase("Equity")]
    [TestCase("News")]
    [TestCase("Risk")]
    public void PersistenceModule_DoesNotReferenceStorageProviders(string module)
    {
        var directory = Path.Combine(RepositoryRoot, "src", "AlgoTrader.Persistence." + module);
        var project = XDocument.Load(Path.Combine(directory, "AlgoTrader.Persistence." + module + ".csproj"));

        Assert.That(project.Descendants("PackageReference"), Is.Empty);
        Assert.That(project.Descendants("ProjectReference").Select(reference => (string?)reference.Attribute("Include")),
            Has.None.Contains(".Sqlite"));
        Assert.That(Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Select(File.ReadAllText), Has.None.Contains("Microsoft.Data.Sqlite"));
    }

    [TestCase("MarketData")]
    [TestCase("Research.Runtime")]
    [TestCase("Data.Runtime")]
    [TestCase("Trading")]
    [TestCase("Prediction")]
    public void StorageIndependentWorkflow_HasNoSqlDriverAdapterReferenceOrSqlCommands(string module)
    {
        var directory = Path.Combine(RepositoryRoot, "src", "AlgoTrader." + module);
        var project = XDocument.Load(Path.Combine(directory, "AlgoTrader." + module + ".csproj"));

        Assert.That(project.Descendants("PackageReference").Select(reference => (string?)reference.Attribute("Include")),
            Has.None.Contains("Sqlite"));
        Assert.That(GetProjectReferences("src/AlgoTrader." + module + "/AlgoTrader." + module + ".csproj"),
            Has.None.Contains(".Sqlite"));
        var sources = Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Select(File.ReadAllText).ToArray();
        Assert.That(sources, Has.None.Contains("Microsoft.Data.Sqlite"));
        Assert.That(sources, Has.None.Contains("CommandText"));
        Assert.That(sources, Has.None.Contains("AdoMarketBarRepository"));
        Assert.That(sources, Has.None.Contains("PredictionSqliteStore"));
        Assert.That(sources, Has.None.Contains("new ResearchArchive"));
    }

    [TestCase("Data")]
    [TestCase("Analysis")]
    [TestCase("Research")]
    [TestCase("Trading")]
    public void EndpointProjects_DoNotReferenceCompositionOrTransitiveSqlProviders(string business)
    {
        var pending = new Queue<string>();
        var visited = new HashSet<string>();
        pending.Enqueue($"src/AlgoTrader.{business}.Endpoints/AlgoTrader.{business}.Endpoints.csproj");
        while (pending.TryDequeue(out var project))
        {
            if (!visited.Add(project))
            {
                continue;
            }
            Assert.That(project, Does.Not.Contain("AlgoTrader.Hosting/"));
            Assert.That(project, Does.Not.Contain(".Sqlite/"));
            var absolute = Path.Combine(RepositoryRoot, project);
            foreach (var reference in GetProjectReferences(project))
            {
                var target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(absolute)!, reference));
                pending.Enqueue(Path.GetRelativePath(RepositoryRoot, target).Replace('\\', '/'));
            }
        }
    }

    [Test]
    public void SecCollector_LivesInProviderIndependentRuntime()
    {
        Assert.That(File.Exists(Path.Combine(RepositoryRoot, "src/AlgoTrader.Data.Runtime/SecCorporateReportImporter.cs")), Is.True);
        Assert.That(File.Exists(Path.Combine(RepositoryRoot, "src/AlgoTrader.Equity/SecSubmissionsParser.cs")), Is.True);
        Assert.That(File.Exists(Path.Combine(RepositoryRoot, "src/AlgoTrader.Equity/SecCompanyFactsParser.cs")), Is.True);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AlgoTrader.sln")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not locate AlgoTrader.sln from the test assembly.");
    }

    [TestCase("Data")]
    [TestCase("Analysis")]
    [TestCase("Research")]
    [TestCase("Trading")]
    public void BusinessApi_HasIndependentEntryPointAndNoPeerApplicationReference(string business)
    {
        var directory = Path.Combine(RepositoryRoot, "src", $"AlgoTrader.{business}.Api");

        Assert.That(File.Exists(Path.Combine(directory, "Program.cs")), Is.True);
        var project = XDocument.Load(Path.Combine(directory, $"AlgoTrader.{business}.Api.csproj"));
        Assert.That((string?)project.Root?.Attribute("Sdk"), Is.EqualTo("Microsoft.NET.Sdk.Web"));
        Assert.That(project.Descendants("ProjectReference").Select(reference => (string?)reference.Attribute("Include")),
            Has.None.Contains(".Api/"));
        Assert.That(project.Descendants("ProjectReference").Select(reference => (string?)reference.Attribute("Include")),
            Does.Contain("../AlgoTrader.Hosting/AlgoTrader.Hosting.csproj"));
    }

    [Test]
    public void Solution_GroupsProjectsByLayer()
    {
        var solution = File.ReadAllText(Path.Combine(RepositoryRoot, "AlgoTrader.sln"));

        foreach (var layer in new[] { "Domain", "Application", "Infrastructure", "Persistence Contracts", "Persistence Providers", "Presentation", "Tests", "Tools" })
        {
            Assert.That(solution, Does.Contain($"= \"{layer}\", \"{layer}\""));
        }
    }
}
