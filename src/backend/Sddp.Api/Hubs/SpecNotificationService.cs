using Sddp.Infrastructure.Persistence.Outbox;
using Microsoft.AspNetCore.SignalR;
using Sddp.Abstractions.Interfaces;

namespace Sddp.Api.Hubs;

/// <summary>
/// SignalR-based Spec status change notification service.
/// Broadcasts status updates to project subscribers through DashboardHub.
/// </summary>
public class SpecNotificationService : ISpecNotificationService
{
    private readonly IHubContext<DashboardHub> _hubContext;
    private readonly ILogger<SpecNotificationService> _logger;
    private readonly IUnitOfWork _work;

    private readonly OutboxDeliveryContext? _delivery;

    public SpecNotificationService(
        IHubContext<DashboardHub> hubContext,
        ILogger<SpecNotificationService> logger, IUnitOfWork work,
        OutboxDeliveryContext? delivery = null)
    {
        _delivery = delivery;
        _hubContext = hubContext;
        _logger = logger;
        _work = work;
    }

    public async Task NotifySpecStatusChangedAsync(
        string tenantId,
        string projectId,
        string specId,
        string fromStatus,
        string toStatus,
        string actorId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            deliveryId = _delivery?.Id,
            specId,
            tenantId,
            projectId,
            fromStatus,
            toStatus,
            actorId,
            reason,
            timestamp = DateTimeOffset.UtcNow
        };

        var groups = await ProjectRealtimeAudience.DashboardGroupsAsync(_work, tenantId, projectId, cancellationToken);
        if (groups.Count == 0) return;
        await _hubContext.Clients.Groups(groups).SendAsync("SpecStatusChanged", payload, cancellationToken);

        _logger.LogInformation(
            "SpecStatusChanged notification sent: Spec {SpecId} {FromStatus} → {ToStatus} (Project: {ProjectId})",
            specId, fromStatus, toStatus, projectId);
    }
}
