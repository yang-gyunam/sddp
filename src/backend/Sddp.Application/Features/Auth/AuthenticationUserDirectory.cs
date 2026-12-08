using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Domain.Entities;

namespace Sddp.Application.Features.Auth;

/// <summary>Reads the SDDP identity and membership data used by authenticated sessions.</summary>
public sealed class AuthenticationUserDirectory(IUnitOfWork unitOfWork)
{
    public async Task<IReadOnlyList<Guid>> GetTenantIdsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var roles = await AuthHelpers.GetUserRolesEntitiesAsync(unitOfWork, userId, cancellationToken);
        return roles.Where(role => role.TenantId is { IsEmpty: false })
            .Select(role => role.TenantId!.Value.ToGuid()).Distinct().Order().ToList();
    }

    public async Task<UserInfo?> GetProfileAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken)
    {
        var user = await unitOfWork.Repository<User>().GetByIdAsync(userId, cancellationToken);
        if (user is not { IsActive: true, IsAI: false })
            return null;
        var memberships = await AuthHelpers.GetUserRolesEntitiesAsync(unitOfWork, userId, cancellationToken);
        var tenantRoles = memberships.Where(role => role.TenantId == GlobalUniqueId.FromGuid(tenantId)).ToList();
        return tenantRoles.Count == 0 ? null : await DescribeAsync(unitOfWork, user.Id, user.Username,
            user.DisplayName, tenantId, tenantRoles, cancellationToken);
    }

    internal static async Task<UserInfo> DescribeAsync(IUnitOfWork unitOfWork, GlobalUniqueId userId,
        string username, string? displayName, GlobalUniqueId tenantId, IReadOnlyList<UserRole> tenantRoles,
        CancellationToken cancellationToken)
    {
        var roles = await AuthHelpers.ResolveRoleNamesAsync(unitOfWork, tenantRoles, cancellationToken)
            .ConfigureAwait(false);
        var permissions = await AuthHelpers.GetUserPermissionsAsync(unitOfWork, tenantRoles, cancellationToken)
            .ConfigureAwait(false);
        return new UserInfo(userId.ToString(), username, displayName ?? username, tenantId.ToString(), roles, permissions);
    }
}
