using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/agents")]
public sealed class MacroEquityAnalysisController(MacroEquityAnalysisRunner runner) : ControllerBase
{
    [HttpGet("macro/profile")]
    public IActionResult MacroProfile() => Ok(new
    {
        AlgorithmVersion = MacroEquityAnalysisProfile.MacroVersion,
        ConfigurationHash = MacroEquityAnalysisProfile.MacroConfigurationHash
    });

    [HttpGet("equity/profile")]
    public IActionResult EquityProfile() => Ok(new
    {
        AlgorithmVersion = MacroEquityAnalysisProfile.EquityVersion,
        ConfigurationHash = MacroEquityAnalysisProfile.EquityConfigurationHash
    });

    [HttpPost("macro/run")]
    public Task<IActionResult> RunMacroAsync(AnalysisContext context, CancellationToken cancellationToken) =>
        RunAsync("Macro", context, cancellationToken);

    [HttpPost("equity/run")]
    public Task<IActionResult> RunEquityAsync(AnalysisContext context, CancellationToken cancellationToken) =>
        RunAsync("Equity", context, cancellationToken);

    private async Task<IActionResult> RunAsync(string agent, AnalysisContext context, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await runner.RunAsync(agent, context, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return UnprocessableEntity(new
            {
                Error = exception.Message
            });
        }
        catch (KeyNotFoundException exception)
        {
            return UnprocessableEntity(new
            {
                Error = exception.Message
            });
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new
            {
                Error = exception.Message
            });
        }
        catch (InvalidDataException exception)
        {
            return UnprocessableEntity(new
            {
                Error = exception.Message
            });
        }
    }
}
