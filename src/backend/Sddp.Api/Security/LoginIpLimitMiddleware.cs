using System.Globalization;
using Sddp.Abstractions.DTOs;
using Sddp.Api.Services;
using StackExchange.Redis;

namespace Sddp.Api.Security;

[AttributeUsage(AttributeTargets.Method)]
public sealed class LoginIpLimitAttribute : Attribute;

public sealed record LoginIpPolicy(int Limit, int WindowSeconds, bool TrustForwardedFor);

public interface ILoginIpWindow
{
    Task<int> AcquireAsync(string address, LoginIpPolicy policy);
}

internal sealed class RedisLoginIpWindow(IConnectionMultiplexer redis, RedisCacheKeyPrefix prefix) : ILoginIpWindow
{
    public async Task<int> AcquireAsync(string address, LoginIpPolicy policy)
    {
        const string acquire = """
            local n = redis.call('INCR', KEYS[1])
            if n == 1 then redis.call('EXPIRE', KEYS[1], ARGV[2]) end
            if n <= tonumber(ARGV[1]) then return 0 end
            return math.max(1, math.ceil(redis.call('PTTL', KEYS[1]) / 1000))
            """;
        return (int)await redis.GetDatabase().ScriptEvaluateAsync(acquire,
            [prefix.Value + "login:ip:" + address], [policy.Limit, policy.WindowSeconds]);
    }
}

public sealed class LoginIpLimitMiddleware(RequestDelegate next)
{
    private static readonly TimeSpan WindowTimeout = TimeSpan.FromSeconds(2);

    public async Task InvokeAsync(HttpContext context, LoginIpPolicy policy)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<LoginIpLimitAttribute>() is null)
        {
            await next(context);
            return;
        }

        int retry;
        try
        {
            var window = context.RequestServices.GetRequiredService<ILoginIpWindow>();
            // Redis can queue writes during failover. Bound this request's wait, never replay the increment.
            retry = await window.AcquireAsync(AuthenticationSecurity.ResolveClientPartition(context, policy.TrustForwardedFor), policy)
                .WaitAsync(WindowTimeout, context.RequestAborted);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers.RetryAfter = "2";
            await context.Response.WriteAsJsonAsync(ApiResponse<object>.Fail("LOGIN_LIMIT_UNAVAILABLE", "Sign-in temporarily unavailable."));
            return;
        }
        if (retry == 0)
        {
            await next(context);
            return;
        }
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers.RetryAfter = retry.ToString(CultureInfo.InvariantCulture);
        await context.Response.WriteAsJsonAsync(ApiResponse<object>.Fail("LOGIN_RATE_LIMITED",
            $"Too many sign-in attempts. Try again in {retry} seconds."));
    }
}
