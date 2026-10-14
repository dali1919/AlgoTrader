using System.Reflection;
using AlgoTrader.Host;
using AlgoTrader.Application.Ports;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class HostServiceRegistrationIntegrationTests
{
    [Test]
    public async Task RegisterAsync_ResolvesStoredDiscoveryWorkflowFromConfiguredSqliteServices()
    {
        await using var database = SqliteTestDatabase.Create($"HostServiceRegistration/{Guid.NewGuid():N}");
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = database.DatabasePath;

        var registrationType = typeof(AlgoTrader.Hosting.BusinessApplicationRunner).Assembly.GetType(
            "AlgoTrader.Host.HostServiceRegistration",
            throwOnError: true)!;
        var register = registrationType.GetMethod(
            "RegisterAsync",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new AssertionException("Host registration entry point was not found.");

        var registrationTask = register.Invoke(null, [builder]) as Task
            ?? throw new AssertionException("Host registration did not return a task.");
        await registrationTask;

        await using var app = builder.Build();
        var initializerType = typeof(AlgoTrader.Hosting.BusinessApplicationRunner).Assembly.GetType(
            "AlgoTrader.Host.HostApplicationInitializer",
            throwOnError: true)!;
        var initialize = initializerType.GetMethod("InitializeAsync")
            ?? throw new AssertionException("Host initializer was not found.");
        await (Task)(initialize.Invoke(null, [app])
            ?? throw new AssertionException("Host initializer did not return a task."));
        var orchestrator = app.Services.GetRequiredService<DiscoveryOrchestrator>();

        Assert.That(orchestrator, Is.Not.Null);
        Assert.That(app.Services.GetRequiredService<INativeSourceVersionReader>(), Is.Not.Null);
        var modules = app.Services.GetRequiredService<AgentModuleCatalog>().Modules;
        Assert.That(modules.All(module => !module.Enabled), Is.True, "Specialists require explicit manual activation.");
        var registrations = app.Services.GetRequiredService<IServiceProviderIsService>();
        foreach (var module in modules)
        {
            var contract = typeof(AgentModuleCatalog).Assembly.GetReferencedAssemblies()
                .Select(Assembly.Load).Select(assembly => assembly.GetType(module.Contract)).FirstOrDefault(type => type is not null);
            Assert.That(contract, Is.Not.Null);
            var expectedVersion = registrations.IsService(contract!) ? "/2" : "/1";
            Assert.That(module.PayloadSchema, Is.EqualTo(module.Name + expectedVersion));
        }
        Assert.That(File.Exists(database.DatabasePath), Is.True);
        var databases = app.Services.GetRequiredService<AlgoTrader.Infrastructure.SpecialistDatabaseOptions>();
        Assert.That(databases.Paths.Values.Distinct().Count(), Is.EqualTo(4));
        Assert.That(databases.Paths.Values.All(File.Exists), Is.True);
        Assert.That(File.Exists(Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "algtrader-industrial.db")), Is.True);
    }
}

