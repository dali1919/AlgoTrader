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
            var adminToken = Environment.GetEnvironmentVariable("ALGOTRADER_ADMIN_TOKEN");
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

            logger.LogError(
                exception,
                "Unhandled request error {TraceId}",
                context.TraceIdentifier);

            context.Response.StatusCode = StatusCodes.Status500InternalServerError;

            var problem = Results.Problem(
                title: "Unexpected server error",
                detail: "See server logs with trace identifier",
                statusCode: StatusCodes.Status500InternalServerError,
                extensions: new Dictionary<string, object?>
                {
                    ["traceId"] = context.TraceIdentifier
                });

            await problem.ExecuteAsync(context);
        }));
    }
}
