using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Sddp.Abstractions.Interfaces;
using Sddp.Api.Constants;
using Sddp.Api.Services;
using Sddp.Application.Features.Auth;

namespace Sddp.Api.Security;

internal interface IAuthenticationProvider
{
    bool UsesPasswordSignIn { get; }
    bool AllowsInitialLocalPassword => UsesPasswordSignIn;
    void Register(IServiceCollection services, IHostEnvironment environment);
}

internal sealed class DatabaseAuthenticationProvider(bool registerBearer = true) : IAuthenticationProvider
{
    public bool UsesPasswordSignIn => true;

    public void Register(IServiceCollection services, IHostEnvironment environment)
    {
        services.AddSingleton<DatabaseJwtOptions>();
        services.AddScoped<IJwtService>(provider => new JwtService(
            provider.GetRequiredService<DatabaseJwtOptions>(), provider.GetRequiredService<ILogger<JwtService>>()));
        services.AddScoped<IAuthenticationSessionService, DatabaseAuthenticationSessionService>();

        // Integration test hosts provide their own refresh store.
        if (!environment.IsEnvironment("Testing"))
        {
            services.AddScoped<IRefreshTokenStore, RedisRefreshTokenStore>();
        }

        if (!registerBearer)
            return;

        const string scheme = JwtBearerDefaults.AuthenticationScheme;
        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = scheme;
            options.DefaultChallengeScheme = scheme;
        }).AddJwtBearer(scheme);
        services.AddOptions<JwtBearerOptions>(scheme)
            .Configure<DatabaseJwtOptions>((options, jwt) =>
            {
                options.TokenValidationParameters = jwt.CreateValidationParameters();
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = ReadHubAccessCookie,
                    OnAuthenticationFailed = ReportExpiration,
                    OnTokenValidated = RequireActiveUserAsync
                };
            })
            .ValidateOnStart();
    }

    private static Task ReadHubAccessCookie(MessageReceivedContext context)
    {
        if (context.Request.Path.StartsWithSegments("/hubs"))
        {
            var token = context.Request.Cookies[AuthCookieNames.HubAccessToken];
            if (!string.IsNullOrWhiteSpace(token))
            {
                context.Token = token;
            }
        }

        return Task.CompletedTask;
    }

    private static Task ReportExpiration(AuthenticationFailedContext context)
    {
        if (context.Exception is SecurityTokenExpiredException)
        {
            context.Response.Headers.Append("X-Token-Expired", "true");
        }

        return Task.CompletedTask;
    }

    private static async Task RequireActiveUserAsync(TokenValidatedContext context)
    {
        if (!SddpAuthenticationPrincipal.TryGetUserId(context.Principal, out var userId))
        {
            context.Fail("Token has no usable subject claim.");
            return;
        }

        // Recheck the current account on REST and SignalR, including tokens issued before deactivation.
        var gate = context.HttpContext.RequestServices.GetRequiredService<IActiveUserGate>();
        if (!await gate.IsActiveAsync(userId, context.HttpContext.RequestAborted))
        {
            context.Fail("The account behind this token is no longer active.");
        }
    }
}
