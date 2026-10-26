using System.Xml.Linq;
using NUnit.Framework;

namespace AlgoTrader.ArchitectureTests;

public sealed class AggregationMetaDependencyTests
{
    [Test]
    public void AggregationMeta_NativeImplementation_UsesContractsWithoutLeakingMlOrSqlIntoSpecialist()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AlgoTrader.sln")))
        {
            directory = directory.Parent;
        }
        Assert.That(directory, Is.Not.Null);
        var root = directory!.FullName;
        var specialist = XDocument.Load(Path.Combine(root, "src/AlgoTrader.Aggregation/AlgoTrader.Aggregation.csproj"));
        Assert.That(specialist.Descendants("PackageReference"), Is.Empty);
        Assert.That(specialist.Descendants("ProjectReference").Select(node => (string)node.Attribute("Include")!),
            Has.All.Matches<string>(value => value.Contains("AlgoTrader.Application/") || value.Contains("AlgoTrader.Domain/")));
        var implementation = XDocument.Load(Path.Combine(root, "src/AlgoTrader.Aggregation.ML/AlgoTrader.Aggregation.ML.csproj"));
        var references = implementation.Descendants("ProjectReference").Select(node => (string)node.Attribute("Include")!).ToArray();
        Assert.That(references, Has.Some.Contains("AlgoTrader.Aggregation/"));
        Assert.That(references, Has.Some.Contains("AlgoTrader.Ensemble.ML/"));
        Assert.That(references, Has.None.Contains(".Sqlite"));
        Assert.That(references, Has.None.Contains("AlgoTrader.Hosting/"));
        var macro = XDocument.Load(Path.Combine(root, "src/AlgoTrader.Macro.ML/AlgoTrader.Macro.ML.csproj"));
        Assert.That(macro.Descendants("ProjectReference").Select(node => (string)node.Attribute("Include")!),
            Has.All.Matches<string>(value => value.Contains("AlgoTrader.Domain/") || value.Contains("AlgoTrader.MachineLearning.Contracts/")));
        Assert.That(File.ReadAllText(Path.Combine(root, "AlgoTrader.sln")), Does.Contain("AlgoTrader.Macro.ML.csproj"));
        Assert.That(File.ReadAllText(Path.Combine(root, "AlgoTrader.sln")), Does.Contain("AlgoTrader.Aggregation.ML.csproj"));
    }
}
