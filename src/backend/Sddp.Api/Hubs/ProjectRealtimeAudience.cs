using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Api.Authorization;
using Sddp.Domain.Entities;

namespace Sddp.Api.Hubs;

internal static class ProjectRealtimeAudience
{
    private static readonly RoleType[] AdminRoles = [RoleType.Admin];

    internal static Task<bool> IsTenantAdminAsync(IScopedAuthorizationService roles, GlobalUniqueId tenantId,
        GlobalUniqueId userId, CancellationToken ct) => roles.HasAnyRoleAsync(userId, tenantId, null, AdminRoles, ct);

    internal static Task<int> CountProjectMembershipsAsync(IUnitOfWork work, GlobalUniqueId projectId,
        GlobalUniqueId userId, CancellationToken ct) => work.Repository<ProjectMember>().CountAsync(
            member => member.ProjectId == projectId && member.UserId == userId && member.IsActive, ct);

    internal static async Task<IReadOnlyList<GlobalUniqueId>> TenantAdminsAsync(IUnitOfWork work,
        GlobalUniqueId tenantId, CancellationToken ct)
    {
        var roles = await work.Repository<Role>().FindAsync(role => role.IsActive && role.Type == RoleType.Admin, ct);
        var roleIds = roles.Select(role => role.Id).ToArray();
        if (roleIds.Length == 0) return [];
        var assignments = await work.Repository<UserRole>().FindAsync(assignment => assignment.IsActive &&
            assignment.TenantId == tenantId && !assignment.ProjectId.HasValue && roleIds.Contains(assignment.RoleId), ct);
        return assignments.Select(assignment => assignment.UserId).Distinct().ToArray();
    }

    internal static async Task<IReadOnlyList<GlobalUniqueId>> ProjectMembersAsync(IUnitOfWork work,
        GlobalUniqueId projectId, CancellationToken ct)
    {
        var members = await work.Repository<ProjectMember>().FindAsync(
            member => member.ProjectId == projectId && member.IsActive, ct);
        return members.Select(member => member.UserId).Distinct().ToArray();
    }

    internal static async Task<IReadOnlyList<GlobalUniqueId>> ProjectReadersAsync(IUnitOfWork work,
        GlobalUniqueId tenantId, GlobalUniqueId projectId, CancellationToken ct)
    {
        var members = await ProjectMembersAsync(work, projectId, ct);
        var admins = await TenantAdminsAsync(work, tenantId, ct);
        return members.Union(admins).ToArray();
    }

    internal static string ConversationGroup(GlobalUniqueId conversationId, bool projectScoped, GlobalUniqueId userId) =>
        projectScoped ? $"conversation:{conversationId}:{userId}" : $"conversation:{conversationId}";

    internal static string SystemDashboard(GlobalUniqueId tenantId, GlobalUniqueId userId) =>
        $"dashboard:system:{tenantId}:{userId}";

    internal static string ProjectDashboard(GlobalUniqueId projectId, GlobalUniqueId userId) =>
        $"dashboard:project:{projectId}:{userId}";

    internal static async Task<IReadOnlyList<string>> DashboardGroupsAsync(IUnitOfWork work,
        string tenantValue, string? projectValue, CancellationToken ct)
    {
        if (!GlobalUniqueId.TryParse(tenantValue, out var tenantId)) return [];
        var admins = await TenantAdminsAsync(work, tenantId, ct);
        var groups = admins.Select(user => SystemDashboard(tenantId, user));
        if (GlobalUniqueId.TryParse(projectValue, out var projectId))
        {
            var project = await work.Repository<Project>().GetByIdAsync(projectId, ct);
            if (project is null || !project.IsActive || project.TenantId != tenantId) return [];
            var members = await ProjectMembersAsync(work, projectId, ct);
            groups = groups.Concat(admins.Union(members).Select(user => ProjectDashboard(projectId, user)));
        }
        return groups.ToArray();
    }
}
