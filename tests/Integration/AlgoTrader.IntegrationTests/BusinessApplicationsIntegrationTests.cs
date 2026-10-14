using AlgoTrader.Host;
using AlgoTrader.Hosting;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class BusinessApplicationsIntegrationTests
{
    [TestCase("http://127.0.0.1:6201", null, "http://127.0.0.1:6201")]
    [TestCase("http://127.0.0.1:6201", "http://127.0.0.1:6202", "http://127.0.0.1:6202")]
    [TestCase(null, null, "http://127.0.0.1:6200")]
    public void ConfigureUrls_ExplicitOverrides_PreservesConfigurationPriority(
        string? environmentUrls, string? argumentUrls, string expectedUrls)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["urls"] = "http://127.0.0.1:6200";
        var args = argumentUrls is null ? Array.Empty<string>() : new[] { "--urls", argumentUrls };

        BusinessApplicationRunner.ConfigureUrls(builder, args, environmentUrls);

        Assert.That(builder.Configuration["urls"], Is.EqualTo(expectedUrls));
    }

    [TestCase(BusinessApplication.Data, "SourcesController", typeof(DataHubWorker))]
    [TestCase(BusinessApplication.Analysis, "MacroEquityAnalysisController", null)]
    [TestCase(BusinessApplication.Research, "DiscoveryController", typeof(ResearchWorker))]
    [TestCase(BusinessApplication.Trading, "OrdersController", typeof(OutboxDispatcher))]
    public async Task RegisterAsync_BusinessApplication_IsolatesControllersAndWorkers(
        BusinessApplication application, string expectedController, Type? expectedWorker)
    {
        await using var database = SqliteTestDatabase.Create($"BusinessApplications/{Guid.NewGuid():N}");
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
        builder.Configuration["Research:Enabled"] = "false";
        builder.Configuration["DataHub:Enabled"] = "false";
        builder.Services.AddSingleton(new BusinessApplicationSelection(application));

        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();
        var feature = new ControllerFeature();
        app.Services.GetRequiredService<ApplicationPartManager>().PopulateFeature(feature);
        var controllers = feature.Controllers.Select(type => type.Name).ToArray();
        var workers = app.Services.GetServices<IHostedService>().Select(worker => worker.GetType())
            .Where(type => type == typeof(DataHubWorker) || type == typeof(ResearchWorker) || type == typeof(OutboxDispatcher)).ToArray();

        Assert.That(controllers, Does.Contain(expectedController));
        Assert.That(feature.Controllers.Select(type => type.Assembly.GetName().Name).Distinct(),
            Is.EquivalentTo(BusinessApplicationCatalog.ControllerAssemblies(application)));
        Assert.That(workers, Is.EquivalentTo(expectedWorker is null ? Array.Empty<Type>() : new[] { expectedWorker }));
        foreach (var controller in feature.Controllers)
        {
            Assert.That(ActivatorUtilities.CreateInstance(app.Services, controller.AsType()), Is.Not.Null);
        }
    }

    [Test]
    public void ControllerAssemblies_UnknownApplication_RejectsSelection()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            BusinessApplicationCatalog.ControllerAssemblies((BusinessApplication)999));
    }

    [Test]
    public void ControllerAssemblies_Composite_PreservesAllBusinessModules()
    {
        var assemblies = BusinessApplicationCatalog.ControllerAssemblies(BusinessApplication.Composite);

        Assert.That(assemblies, Has.Length.EqualTo(5));
        Assert.That(assemblies, Does.Contain("AlgoTrader.Hosting"));
        foreach (var application in new[] { BusinessApplication.Data, BusinessApplication.Analysis, BusinessApplication.Research, BusinessApplication.Trading })
        {
            Assert.That(BusinessApplicationCatalog.ControllerAssemblies(application), Is.SubsetOf(assemblies));
        }
    }
}
