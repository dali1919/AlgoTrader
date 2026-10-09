using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public static class ResilientHttp
{
    // Retry only safe/idempotent requests. No retry for POST orders or non-idempotent mutations.
    public static async Task<HttpResponseMessage> GetAsync(HttpClient client, Uri uri, ILogger logger, CancellationToken cancellationToken, int maxAttempts = 4)
    {
        if (maxAttempts is < 1 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        }

        for (int attempt = 1; ; attempt++)
        {
            HttpResponseMessage? response = null;
            try
            {
                response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!Transient(response.StatusCode) || attempt == maxAttempts)
                {
                    return response;
                }

                var delay = Delay(response.Headers.RetryAfter, attempt);
                logger.LogWarning("HTTP {Status} from {Host}; retry {Attempt}/{Max} in {DelayMs}ms", (int)response.StatusCode, uri.Host, attempt, maxAttempts, delay.TotalMilliseconds);
                response.Dispose();
                await Task.Delay(delay, cancellationToken);
            }
            catch (HttpRequestException ex) when (attempt < maxAttempts && !cancellationToken.IsCancellationRequested)
            {
                var delay = Delay(null, attempt);
                logger.LogWarning(ex, "HTTP transient failure at {Host}; retry {Attempt}", uri.Host, attempt);
                await Task.Delay(delay, cancellationToken);
            }
        }
    }

    private static bool Transient(HttpStatusCode s) => s is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout || (int)s >= 500;
    private static TimeSpan Delay(RetryConditionHeaderValue? retry, int attempt)
    {
        if (retry?.Delta is { } d)
        {
            return TimeSpan.FromMilliseconds(Math.Clamp(d.TotalMilliseconds, 100, 30_000));
        }

        if (retry?.Date is { } date)
        {
            return TimeSpan.FromMilliseconds(Math.Clamp((date - DateTimeOffset.UtcNow).TotalMilliseconds, 100, 30_000));
        }

        return TimeSpan.FromMilliseconds(Math.Min(10_000, 250 * Math.Pow(2, attempt - 1)) + RandomNumberGenerator.GetInt32(0, 250));
    }
}
