using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace Sddp.Api.HealthChecks;

/// <summary>
/// Verifies an authenticated command through the API's Redis connection.
/// </summary>
public sealed class RedisConnectivityHealthCheck(IConnectionMultiplexer redis) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await redis.GetDatabase().PingAsync().WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
            return HealthCheckResult.Healthy("Redis command succeeded.");
        }
        catch (TimeoutException)
        {
            return HealthCheckResult.Unhealthy("Redis command timed out.");
        }
        catch (RedisException)
        {
            return HealthCheckResult.Unhealthy("Redis command failed.");
        }
    }
}
