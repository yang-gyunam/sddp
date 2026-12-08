using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.ValueObjects;

namespace Sddp.Abstractions.Interfaces;

/// <summary>Issues and manages the SDDP session after the login provider verifies the caller.</summary>
public interface IAuthenticationSessionService
{
    /// <summary>Opens a session using the credential stamp captured when the caller was verified.</summary>
    Task<AuthenticationSession> OpenAsync(
        VerifiedSessionUser user,
        string? requestedTenantId,
        string credentialStamp,
        CancellationToken cancellationToken);

    Task<AuthenticationSession> RefreshAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary>Ends the session and returns the user ID for the logout audit event, when available.</summary>
    Task<GlobalUniqueId?> CloseAsync(string? refreshToken, CancellationToken cancellationToken);
}

public sealed record VerifiedSessionUser(
    GlobalUniqueId Id,
    string Username,
    string? DisplayName,
    bool RequirePasswordChange);

public sealed record AuthenticationSession(
    GlobalUniqueId UserId,
    string AccessToken,
    string RefreshToken,
    int ExpiresIn,
    UserInfo User,
    bool RequirePasswordChange);
