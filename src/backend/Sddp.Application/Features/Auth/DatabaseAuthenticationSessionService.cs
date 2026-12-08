using Microsoft.Extensions.Logging;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Domain.Entities;

namespace Sddp.Application.Features.Auth;

/// <summary>JWT and refresh session lifecycle for the built-in DB authentication mode.</summary>
public sealed class DatabaseAuthenticationSessionService(
    IUnitOfWork unitOfWork,
    IJwtService jwtService,
    IRefreshTokenStore refreshTokenStore,
    ILogger<DatabaseAuthenticationSessionService> logger) : IAuthenticationSessionService
{
    private TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(jwtService.RefreshTokenExpirationDays);

    public async Task<AuthenticationSession> OpenAsync(
        VerifiedSessionUser user,
        string? requestedTenantId,
        string credentialStamp,
        CancellationToken cancellationToken)
    {
        var memberships = await AuthHelpers.GetUserRolesEntitiesAsync(unitOfWork, user.Id, cancellationToken)
            .ConfigureAwait(false);
        var tenantId = AuthHelpers.ResolveTenantId(memberships, requestedTenantId);
        var userInfo = await ResolveUserInfoAsync(user, tenantId, memberships, cancellationToken)
            .ConfigureAwait(false);
        var session = IssueTokens(user, tenantId, userInfo);

        await refreshTokenStore.StoreAsync(user.Id, session.RefreshToken, RefreshTokenLifetime,
            cancellationToken, tenantId, credentialStamp).ConfigureAwait(false);

        return session;
    }

    public async Task<AuthenticationSession> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new UnauthorizedException("Refresh token is required");

        // Read first so a transient database failure leaves the current session usable.
        var currentSession = await refreshTokenStore.GetSessionAsync(refreshToken, cancellationToken)
            .ConfigureAwait(false);
        if (currentSession is null)
            throw new UnauthorizedException("Invalid refresh token");

        var user = await unitOfWork.Repository<User>().GetByIdAsync(currentSession.UserId, cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            await refreshTokenStore.RemoveAsync(refreshToken, cancellationToken).ConfigureAwait(false);
            throw new UnauthorizedException("Invalid refresh token");
        }

        if (!user.IsActive || user.IsAI)
        {
            logger.LogWarning("Refresh rejected: Account is not eligible - {Username}", user.Username);
            await refreshTokenStore.RemoveAsync(refreshToken, cancellationToken).ConfigureAwait(false);
            throw new UnauthorizedException("Invalid refresh token");
        }

        // Older sessions without a stamp must sign in again. A CLI password reset can change the
        // password without revoking the stored session, so validate the stamp on every refresh.
        if (currentSession.CredentialStamp is not { } stamp
            || !string.Equals(stamp, AuthHelpers.CredentialStamp(user), StringComparison.Ordinal))
        {
            logger.LogWarning("Refresh rejected: Session has no stamp of the current password - {Username}", user.Username);
            await refreshTokenStore.RemoveAsync(refreshToken, cancellationToken).ConfigureAwait(false);
            throw new UnauthorizedException("Invalid refresh token");
        }

        var memberships = await AuthHelpers.GetUserRolesEntitiesAsync(unitOfWork, user.Id, cancellationToken)
            .ConfigureAwait(false);
        var tenantId = currentSession.TenantId;
        if (!memberships.Any(role => role.TenantId == tenantId))
        {
            await refreshTokenStore.RemoveAsync(refreshToken, cancellationToken).ConfigureAwait(false);
            throw new UnauthorizedException("Session tenant membership is no longer active");
        }

        var verifiedUser = new VerifiedSessionUser(user.Id, user.Username, user.DisplayName, user.RequirePasswordChange);
        var userInfo = await ResolveUserInfoAsync(verifiedUser, tenantId, memberships, cancellationToken)
            .ConfigureAwait(false);
        var replacement = IssueTokens(verifiedUser, tenantId, userInfo);

        // Validate the expected tenant and generation and replace the refresh token atomically.
        if (!await refreshTokenStore.RotateAsync(user.Id, refreshToken, replacement.RefreshToken,
                RefreshTokenLifetime, cancellationToken, tenantId).ConfigureAwait(false))
            throw new UnauthorizedException("Invalid refresh token");

        logger.LogInformation("Token refreshed for user: {Username}", user.Username);
        return replacement;
    }

    public async Task<GlobalUniqueId?> CloseAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            return null;

        var userId = await refreshTokenStore.GetUserIdAsync(refreshToken, cancellationToken).ConfigureAwait(false);
        await refreshTokenStore.RemoveAsync(refreshToken, cancellationToken).ConfigureAwait(false);
        return userId;
    }

    private Task<UserInfo> ResolveUserInfoAsync(
        VerifiedSessionUser user,
        GlobalUniqueId tenantId,
        IReadOnlyList<UserRole> memberships,
        CancellationToken cancellationToken)
    {
        var tenantRoles = memberships.Where(role => role.TenantId == tenantId).ToList();
        return AuthenticationUserDirectory.DescribeAsync(unitOfWork, user.Id, user.Username, user.DisplayName,
            tenantId, tenantRoles, cancellationToken);
    }

    private AuthenticationSession IssueTokens(VerifiedSessionUser user, GlobalUniqueId tenantId, UserInfo userInfo)
    {
        var accessToken = jwtService.GenerateAccessToken(user.Id, user.Username, tenantId, user.DisplayName);
        var refreshToken = jwtService.GenerateRefreshToken();
        return new AuthenticationSession(user.Id, accessToken, refreshToken,
            jwtService.AccessTokenExpirationMinutes * 60, userInfo, user.RequirePasswordChange);
    }
}
