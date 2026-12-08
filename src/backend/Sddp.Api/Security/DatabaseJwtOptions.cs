using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Sddp.Api.Security;

internal sealed class DatabaseJwtOptions
{
    private const string SigningAlgorithm = SecurityAlgorithms.HmacSha256;
    private readonly SymmetricSecurityKey _signingKey;

    public DatabaseJwtOptions(IConfiguration configuration)
    {
        var jwt = configuration.GetSection("Jwt");
        var secret = jwt["Secret"] ?? throw new InvalidOperationException("JWT Secret is not configured");
        _signingKey = new SymmetricSecurityKey(DatabaseSessionGeneration.SigningKey(
            Encoding.UTF8.GetBytes(secret), configuration));
        Issuer = jwt["Issuer"] ?? "sddp-api";
        Audience = jwt["Audience"] ?? "sddp-client";
        AccessTokenExpirationMinutes = int.TryParse(jwt["AccessTokenExpirationMinutes"], out var accessMinutes)
            ? accessMinutes : 30;
        RefreshTokenExpirationDays = int.TryParse(jwt["RefreshTokenExpirationDays"], out var refreshDays)
            ? refreshDays : 7;
    }

    public string Issuer { get; }
    public string Audience { get; }
    public int AccessTokenExpirationMinutes { get; }
    public int RefreshTokenExpirationDays { get; }

    public SigningCredentials CreateSigningCredentials() => new(_signingKey, SigningAlgorithm);

    public TokenValidationParameters CreateValidationParameters(bool validateLifetime = true) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = Audience,
        ValidateLifetime = validateLifetime,
        RequireSignedTokens = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = _signingKey,
        ValidAlgorithms = [SigningAlgorithm],
        ClockSkew = TimeSpan.Zero
    };
}

internal static partial class DatabaseSessionGeneration
{
    internal static string CachePrefix(string prefix, IConfiguration? configuration)
    {
        if (configuration is not null)
            ConfigureEditionCachePrefix(configuration, ref prefix);
        return prefix;
    }

    internal static byte[] SigningKey(byte[] configuredKey, IConfiguration configuration)
    {
        ConfigureEditionSigningKey(configuration, ref configuredKey);
        return configuredKey;
    }

    static partial void ConfigureEditionCachePrefix(IConfiguration configuration, ref string prefix);
    static partial void ConfigureEditionSigningKey(IConfiguration configuration, ref byte[] configuredKey);
}
