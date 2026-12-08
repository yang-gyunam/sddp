using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Api.Security;

namespace Sddp.Api.Services;

/// <summary>
/// JWT token service implementation.
/// </summary>
public class JwtService : IJwtService
{
    private readonly DatabaseJwtOptions _options;
    private readonly ILogger<JwtService> _logger;

    public int AccessTokenExpirationMinutes => _options.AccessTokenExpirationMinutes;
    public int RefreshTokenExpirationDays => _options.RefreshTokenExpirationDays;

    public JwtService(
        IConfiguration configuration,
        ILogger<JwtService> logger)
        : this(new DatabaseJwtOptions(configuration), logger)
    {
    }

    internal JwtService(DatabaseJwtOptions options, ILogger<JwtService> logger)
    {
        _options = options;
        _logger = logger;
    }

    public string GenerateAccessToken(
        GlobalUniqueId userId,
        string username,
        GlobalUniqueId tenantId,
        string? displayName = null)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(JwtRegisteredClaimNames.UniqueName, username),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(JwtRegisteredClaimNames.Iat, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
            new(SddpAuthenticationPrincipal.TenantIdClaimType, tenantId.ToString()),
            new("name", displayName ?? username)
        };

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.AddMinutes(AccessTokenExpirationMinutes),
            signingCredentials: _options.CreateSigningCredentials());

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public string GenerateRefreshToken()
    {
        var randomBytes = new byte[64];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(randomBytes);
        return Convert.ToBase64String(randomBytes);
    }

    public ClaimsPrincipal? GetPrincipalFromExpiredToken(string token)
    {
        try
        {
            var tokenHandler = new JwtSecurityTokenHandler();
            return tokenHandler.ValidateToken(token, _options.CreateValidationParameters(validateLifetime: false), out _);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to parse expired JWT token. tokenLength={TokenLength}, exceptionType={ExceptionType}",
                token?.Length ?? 0,
                ex.GetType().Name);
            return null;
        }
    }
}
