using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Api.Authorization;
using Sddp.Domain.Entities;

namespace Sddp.Api.Hubs;

/// <summary>
/// Dashboard Hub
/// dashboard
/// </summary>
[Authorize]
public class DashboardHub : Hub
{
    private readonly ILogger<DashboardHub> _logger;
    private readonly IUnitOfWork _work;
    private readonly IScopedAuthorizationService _roles;

    public DashboardHub(ILogger<DashboardHub> logger, IUnitOfWork work, IScopedAuthorizationService roles)
    {
        _logger = logger;
        _work = work;
        _roles = roles;
    }

    /// <summary>
    /// dashboard
    /// </summary>
    /// <param name="view">dashboard: "my", "system", "project"</param>
    /// <param name="projectId">project dashboard project ID</param>
    public async Task SubscribeDashboard(string view, string? projectId = null)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            throw new HubException("User not authenticated");
        }

        var groupName = await ResolveGroupAsync(view, projectId, userId, checkAccess: true);
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);

        _logger.LogInformation(
            "User {UserId} subscribed to dashboard {View} (project: {ProjectId})",
            userId, view, projectId ?? "N/A");
    }

    /// <summary>
    /// dashboard
    /// </summary>
    public async Task UnsubscribeDashboard(string view, string? projectId = null)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            throw new HubException("User not authenticated");
        }

        var groupName = await ResolveGroupAsync(view, projectId, userId, checkAccess: false);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);

        _logger.LogInformation(
            "User {UserId} unsubscribed from dashboard {View} (project: {ProjectId})",
            userId, view, projectId ?? "N/A");
    }

    /// <summary>
    ///
    /// </summary>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = GetUserId();
        _logger.LogInformation(
            "Dashboard user {UserId} disconnected. Exception: {Exception}",
            userId, exception?.Message);

        await base.OnDisconnectedAsync(exception);
    }

    #region Helper Methods

    private string? GetUserId()
    {
        return Context.User?.FindFirst("sub")?.Value
            ?? Context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
    }

    private async Task<string> ResolveGroupAsync(string view, string? projectId, string userId, bool checkAccess)
    {
        if (string.Equals(view, "my", StringComparison.OrdinalIgnoreCase)) return $"dashboard:my:{userId}";
        if (!GlobalUniqueId.TryParse(userId, out var user) ||
            !GlobalUniqueId.TryParse(Context.User?.FindFirst("tenant_id")?.Value, out var tenant))
            throw new HubException("Dashboard unavailable");

        var ct = Context.ConnectionAborted;
        if (string.Equals(view, "system", StringComparison.OrdinalIgnoreCase))
        {
            if (!checkAccess || await ProjectRealtimeAudience.IsTenantAdminAsync(_roles, tenant, user, ct))
                return ProjectRealtimeAudience.SystemDashboard(tenant, user);
        }
        else if (string.Equals(view, "project", StringComparison.OrdinalIgnoreCase) &&
            GlobalUniqueId.TryParse(projectId, out var project))
        {
            if (!checkAccess) return ProjectRealtimeAudience.ProjectDashboard(project, user);
            var current = await _work.Repository<Project>().GetByIdAsync(project, ct);
            if (current is { IsActive: true } && current.TenantId == tenant &&
                (await ProjectRealtimeAudience.IsTenantAdminAsync(_roles, tenant, user, ct) ||
                await ProjectRealtimeAudience.CountProjectMembershipsAsync(_work, project, user, ct) > 0))
                return ProjectRealtimeAudience.ProjectDashboard(project, user);
        }
        throw new HubException("Dashboard unavailable");
    }

    #endregion
}

/// <summary>
/// DashboardHub (Typed Hub)
/// </summary>
public interface IDashboardHubClient
{
    Task StatisticUpdated(object payload);
    Task ActivityUpdated(object payload);
    Task SpecStatusChanged(object payload);
    Task NewNotification(object payload);
}
