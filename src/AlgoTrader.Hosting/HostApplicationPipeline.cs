using System.Collections.Generic;
using System.Text.Json;
using AlgoTrader.HostV6;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AlgoTrader.Host;

internal static class HostApplicationPipeline
{
    public static void Configure(WebApplication app)
    {
        ConfigureSwagger(app);
        MapHealthEndpoints(app);
        UseApiAuthorization(app);
        UseExceptionHandling(app);
        app.MapControllers();
    }

    private static void ConfigureSwagger(WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            return;
        }

        app.UseSwagger();
        app.UseSwaggerUI();
    }

    private static void MapHealthEndpoints(WebApplication app)
    {
        app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }));

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            ResponseWriter = WriteHealthCheckResponseAsync
        });

        app.MapGet(
            "/health",
            () => Results.Ok(new { status = "alive", readiness = "/health/ready" }));
    }

    private static async Task WriteHealthCheckResponseAsync(
        HttpContext context,
        HealthReport report)
    {
        context.Response.ContentType = "application/json";

        var response = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new
                {
                    status = entry.Value.Status.ToString(),
                    description = entry.Value.Description,
                    data = entry.Value.Data
                })
        };

        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            response,
            cancellationToken: context.RequestAborted);
    }

    private static void UseApiAuthorization(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var requestIsApi = context.Request.Path.StartsWithSegments("/api");
            var adminToken = app.Configuration["ALGOTRADER_ADMIN_TOKEN"];
            var suppliedToken = context.Request.Headers["X-Admin-Token"].ToString();

            if (requestIsApi && !ApiRequestAuthorization.IsAuthorized(adminToken, suppliedToken))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = "ApiKey";
                return;
            }

            await next();
        });
    }

    private static void UseExceptionHandling(WebApplication app)
    {
        app.UseExceptionHandler(handler => handler.Run(async context =>
        {
            var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            var logger = context.RequestServices
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger("UnhandledException");

            var status = exception switch
            {
                ArgumentException => StatusCodes.Status400BadRequest,
                AlgoTrader.Application.OperationInProgressException => StatusCodes.Status409Conflict,
                AlgoTrader.Domain.ContentReadLimitExceededException => StatusCodes.Status413PayloadTooLarge,
                _ => StatusCodes.Status500InternalServerError
            };
            logger.Log(status == StatusCodes.Status500InternalServerError ? LogLevel.Error : LogLevel.Warning,
                exception,
                "Unhandled request error {TraceId}",
                context.TraceIdentifier);

            context.Response.StatusCode = status;

            var problem = Results.Problem(
                title: status == 500 ? "Unexpected server error" : "Request rejected",
                detail: status == 500 ? "See server logs with trace identifier" : exception?.Message,
                statusCode: status,
                extensions: new Dictionary<string, object?>
                {
                    ["traceId"] = context.TraceIdentifier
                });

            await problem.ExecuteAsync(context);
        }));
    }
}
