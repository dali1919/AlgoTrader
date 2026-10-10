using System.Reflection;
using System.Runtime.InteropServices;
using AlgoTrader.Application;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api")]
public sealed class SystemController(
    IConfiguration configuration,
    DocumentFilterOptions filterOptions,
    MonthlyDocumentQuota quota,
    DataHubOptions dataHubOptions) : ControllerBase
{
    [HttpGet("version")]
    public IActionResult GetVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(SystemController).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";

        return Ok(new
        {
            version,
            commit = configuration["GIT_COMMIT"],
            framework = RuntimeInformation.FrameworkDescription
        });
    }

    [HttpGet("telemetry/research")]
    public IActionResult GetResearchTelemetry()
    {
        return Ok(ResearchPipelineTelemetry.GetSnapshot());
    }

    [HttpGet("config/limits")]
    public async Task<IActionResult> GetLimitsAsync(CancellationToken cancellationToken)
    {
        return Ok(new
        {
            monthlyDocumentLimit = filterOptions.MaximumDocumentsPerMonth,
            usedThisMonth = await quota.GetUsedAsync(cancellationToken),
            maxAssets = dataHubOptions.MaxAssets,
            assets = dataHubOptions.Assets,
            minimumCharacters = filterOptions.MinimumCharacters,
            maximumCharacters = filterOptions.MaximumCharacters,
            minimumRelevantTerms = filterOptions.MinimumRelevantTerms
        });
    }
}
