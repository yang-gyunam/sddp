using Sddp.Abstractions.Interfaces;
using Sddp.Api.Security;
using Sddp.Api.Services;

namespace Sddp.Api.Extensions;

public static partial class SddpAuthenticationExtensions
{
    public static IServiceCollection AddSddpAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddActiveUserProtection(environment);
        services.AddAuthenticationSecurity(configuration);
        services.AddScoped<IPasswordHasher, BcryptPasswordHasher>();

        ResolveProvider(configuration).Register(services, environment);
        return services;
    }

    internal static IAuthenticationProvider ResolveProvider(IConfiguration configuration)
    {
        var mode = configuration["Authentication:Provider"] ?? "db";
        IAuthenticationProvider? provider = mode == "db" ? new DatabaseAuthenticationProvider() : null;
        ConfigureEditionAuthenticationProvider(configuration, ref provider);
        return provider ?? throw new InvalidOperationException("Authentication:Provider is unavailable in this edition.");
    }

    static partial void ConfigureEditionAuthenticationProvider(
        IConfiguration configuration, ref IAuthenticationProvider? provider);
}
