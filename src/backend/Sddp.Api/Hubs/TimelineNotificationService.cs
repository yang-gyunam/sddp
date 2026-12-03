using Microsoft.AspNetCore.SignalR;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Interfaces;

namespace Sddp.Api.Hubs;

/// <summary>
/// SignalR-based timeline activity notification service.
/// Broadcasts activity updates to system subscribers through DashboardHub.
/// </summary>
public class TimelineNotificationService : ITimelineNotificationService
{
    private readonly IHubContext<DashboardHub> _hubContext;
    private readonly ILogger<TimelineNotificationService> _logger;
    private readonly IUnitOfWork _work;

    public TimelineNotificationService(
        IHubContext<DashboardHub> hubContext,
        ILogger<TimelineNotificationService> logger, IUnitOfWork work)
    {
        _hubContext = hubContext;
        _logger = logger;
        _work = work;
    }

    public async Task NotifyActivityCreatedAsync(
        string tenantId,
        string? projectId,
        AuditLogDto activity,
        CancellationToken cancellationToken = default)
    {
        var groups = await ProjectRealtimeAudience.DashboardGroupsAsync(_work, tenantId, projectId, cancellationToken);
        if (groups.Count == 0) return;
        await _hubContext.Clients.Groups(groups).SendAsync("ActivityUpdated", activity, cancellationToken);

        _logger.LogDebug(
            "ActivityUpdated notification sent: {Action} {ResourceType} {ResourceId} (Tenant: {TenantId})",
            activity.Action, activity.ResourceType, activity.ResourceId, tenantId);
    }
}
