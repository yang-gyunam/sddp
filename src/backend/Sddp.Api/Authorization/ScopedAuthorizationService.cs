using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Domain.Entities;

namespace Sddp.Api.Authorization;

public interface IScopedAuthorizationService
{
    Task<IReadOnlyList<string>> GetPermissionsAsync(
        GlobalUniqueId userId, GlobalUniqueId tenantId, GlobalUniqueId? projectId,
        CancellationToken cancellationToken = default);

    Task<bool> HasPermissionAsync(
        GlobalUniqueId userId,
        GlobalUniqueId tenantId,
        GlobalUniqueId? projectId,
        string permissionCode,
        CancellationToken cancellationToken = default);

    Task<bool> HasAnyRoleAsync(
        GlobalUniqueId userId,
        GlobalUniqueId tenantId,
        GlobalUniqueId? projectId,
        IReadOnlyCollection<RoleType> roleTypes,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The permissions and scoped role types of each project, read with a fixed number of queries.
    /// Each entry equals what <see cref="GetPermissionsAsync"/> and <see cref="HasAnyRoleAsync"/> give
    /// for that project alone.
    /// </summary>
    Task<IReadOnlyDictionary<GlobalUniqueId, ProjectAuthority>> GetProjectAuthoritiesAsync(
        GlobalUniqueId userId,
        GlobalUniqueId tenantId,
        IReadOnlyCollection<GlobalUniqueId> projectIds,
        CancellationToken cancellationToken = default);
}

/// <summary>A user's permissions and role types inside one project.</summary>
public sealed record ProjectAuthority(IReadOnlyList<string> Permissions, IReadOnlyList<RoleType> RoleTypes);

/// <summary>
/// Resolves active roles for the current tenant and project instead of trusting JWT role claims.
/// </summary>
public sealed class ScopedAuthorizationService : IScopedAuthorizationService
{
    private readonly IUnitOfWork _unitOfWork;

    public ScopedAuthorizationService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<IReadOnlyList<string>> GetPermissionsAsync(
        GlobalUniqueId userId, GlobalUniqueId tenantId, GlobalUniqueId? projectId,
        CancellationToken cancellationToken = default)
    {
        var roles = await ResolveScopedRolesAsync(userId, tenantId, projectId, cancellationToken);
        if (roles.Count == 0) return [];
        var permissions = await _unitOfWork.Repository<Permission>().FindAsync(p => p.IsActive, cancellationToken);
        if (roles.Any(r => r.Type == RoleType.Admin))
            return PermissionCodes(roles, permissions, []);
        var roleIds = roles.Select(r => r.Id).ToHashSet();
        var mappings = await _unitOfWork.Repository<RolePermission>().FindAsync(
            m => m.IsActive && roleIds.Contains(m.RoleId), cancellationToken);
        return PermissionCodes(roles, permissions, mappings);
    }

    public async Task<IReadOnlyDictionary<GlobalUniqueId, ProjectAuthority>> GetProjectAuthoritiesAsync(
        GlobalUniqueId userId,
        GlobalUniqueId tenantId,
        IReadOnlyCollection<GlobalUniqueId> projectIds,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<GlobalUniqueId, ProjectAuthority>();
        if (projectIds.Count == 0) return result;
        var (assignments, rolesById) = await LoadTenantRolesAsync(userId, tenantId, cancellationToken);
        IReadOnlyList<Permission> permissions = [];
        IReadOnlyList<RolePermission> mappings = [];
        if (rolesById.Count > 0)
        {
            permissions = await _unitOfWork.Repository<Permission>().FindAsync(p => p.IsActive, cancellationToken);
            var roleIds = rolesById.Keys.ToHashSet();
            mappings = await _unitOfWork.Repository<RolePermission>().FindAsync(
                m => m.IsActive && roleIds.Contains(m.RoleId), cancellationToken);
        }

        foreach (var projectId in projectIds.Distinct())
        {
            var roles = ScopeRoles(assignments, rolesById, projectId);
            result[projectId] = new ProjectAuthority(
                PermissionCodes(roles, permissions, mappings),
                roles.Select(role => role.Type).Distinct().ToArray());
        }

        return result;
    }

    /// <summary>The permission codes granted by <paramref name="scopedRoles"/>; an admin role grants every active one.</summary>
    private static string[] PermissionCodes(
        IReadOnlyCollection<Role> scopedRoles,
        IReadOnlyList<Permission> permissions,
        IReadOnlyList<RolePermission> mappings)
    {
        if (scopedRoles.Count == 0) return [];
        if (scopedRoles.Any(r => r.Type == RoleType.Admin))
            return permissions.Where(p => p.IsActive).Select(p => p.Code).Distinct().Order().ToArray();
        var roleIds = scopedRoles.Select(r => r.Id).ToHashSet();
        var permissionIds = mappings.Where(m => m.IsActive && roleIds.Contains(m.RoleId))
            .Select(m => m.PermissionId).ToHashSet();
        return permissions.Where(p => p.IsActive && permissionIds.Contains(p.Id))
            .Select(p => p.Code).Distinct().Order().ToArray();
    }

    public async Task<bool> HasPermissionAsync(
        GlobalUniqueId userId,
        GlobalUniqueId tenantId,
        GlobalUniqueId? projectId,
        string permissionCode,
        CancellationToken cancellationToken = default)
    {
        var scopedRoles = await ResolveScopedRolesAsync(
            userId, tenantId, projectId, cancellationToken);

        if (scopedRoles.Count == 0)
        {
            return false;
        }

        // Tenant admins have every permission inside their tenant.
        if (scopedRoles.Any(role => role.Type == RoleType.Admin))
        {
            return true;
        }

        var permissions = await _unitOfWork.Repository<Permission>().FindAsync(
            permission => permission.IsActive && permission.Code == permissionCode,
            cancellationToken);
        var permission = permissions.SingleOrDefault(candidate => candidate.IsActive);
        if (permission is null)
        {
            return false;
        }

        var roleIds = scopedRoles.Select(role => role.Id).ToHashSet();
        var mappings = await _unitOfWork.Repository<RolePermission>().FindAsync(
            mapping => mapping.IsActive
                && mapping.PermissionId == permission.Id
                && roleIds.Contains(mapping.RoleId),
            cancellationToken);

        return mappings.Any(mapping => mapping.IsActive);
    }

    public async Task<bool> HasAnyRoleAsync(
        GlobalUniqueId userId,
        GlobalUniqueId tenantId,
        GlobalUniqueId? projectId,
        IReadOnlyCollection<RoleType> roleTypes,
        CancellationToken cancellationToken = default)
    {
        var scopedRoles = await ResolveScopedRolesAsync(
            userId, tenantId, projectId, cancellationToken);
        return scopedRoles.Any(role => roleTypes.Contains(role.Type));
    }

    private async Task<IReadOnlyList<Role>> ResolveScopedRolesAsync(
        GlobalUniqueId userId,
        GlobalUniqueId tenantId,
        GlobalUniqueId? projectId,
        CancellationToken cancellationToken)
    {
        var (assignments, rolesById) = await LoadTenantRolesAsync(userId, tenantId, cancellationToken);
        return ScopeRoles(assignments, rolesById, projectId);
    }

    /// <summary>The user's active assignments in the tenant and their active roles.</summary>
    private async Task<(IReadOnlyList<UserRole> Assignments, Dictionary<GlobalUniqueId, Role> RolesById)> LoadTenantRolesAsync(
        GlobalUniqueId userId,
        GlobalUniqueId tenantId,
        CancellationToken cancellationToken)
    {
        var assignments = await _unitOfWork.Repository<UserRole>().FindAsync(
            assignment => assignment.IsActive
                && assignment.UserId == userId
                && assignment.TenantId.HasValue
                && assignment.TenantId.Value == tenantId,
            cancellationToken);

        assignments = assignments.Where(assignment => assignment.IsActive).ToList();

        if (assignments.Count == 0)
        {
            return (assignments, []);
        }

        var assignedRoleIds = assignments.Select(assignment => assignment.RoleId).ToHashSet();
        var roles = await _unitOfWork.Repository<Role>().FindAsync(
            role => role.IsActive && assignedRoleIds.Contains(role.Id),
            cancellationToken);
        return (assignments, roles.Where(role => role.IsActive).ToDictionary(role => role.Id));
    }

    private static IReadOnlyList<Role> ScopeRoles(
        IReadOnlyList<UserRole> assignments,
        Dictionary<GlobalUniqueId, Role> rolesById,
        GlobalUniqueId? projectId)
    {
        var scopedRoleIds = assignments
            .Where(assignment => rolesById.TryGetValue(assignment.RoleId, out var role)
                && IsAssignmentInScope(assignment, role.Type, projectId))
            .Select(assignment => assignment.RoleId)
            .ToHashSet();

        return rolesById.Values.Where(role => scopedRoleIds.Contains(role.Id)).ToList();
    }

    private static bool IsAssignmentInScope(
        UserRole assignment,
        RoleType roleType,
        GlobalUniqueId? projectId)
    {
        if (roleType is RoleType.Admin or RoleType.AIAgent)
        {
            return !assignment.ProjectId.HasValue;
        }

        return projectId.HasValue
            && assignment.ProjectId.HasValue
            && assignment.ProjectId.Value == projectId.Value;
    }
}
