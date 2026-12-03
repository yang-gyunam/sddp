using Sddp.Infrastructure.Persistence.Outbox;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Domain.Entities;

namespace Sddp.Api.Hubs;

/// <summary>
/// Conversation Hub
/// </summary>
public class ConversationHubService : IConversationHubService
{
    private readonly IHubContext<ConversationHub> _hubContext;
    private readonly ILogger<ConversationHubService> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IPresenceTracker _presenceTracker;

    private readonly OutboxDeliveryContext? _delivery;

    public ConversationHubService(
        IHubContext<ConversationHub> hubContext,
        ILogger<ConversationHubService> logger,
        IServiceScopeFactory scopeFactory,
        IPresenceTracker presenceTracker,
        OutboxDeliveryContext? delivery = null)
    {
        _delivery = delivery;
        _hubContext = hubContext;
        _logger = logger;
        _scopeFactory = scopeFactory;
        _presenceTracker = presenceTracker;
    }

    public async Task BroadcastNewMessageAsync(string conversationId, MessageDto message)
    {
        _logger.LogDebug(
            "Broadcasting new message {MessageId} to conversation {ConversationId}",
            message.Id, conversationId);

        await SendToActiveMembersAsync(conversationId, "NewMessage", message).ConfigureAwait(false);
    }

    public async Task BroadcastMessageEditedAsync(string conversationId, MessageDto message)
    {
        _logger.LogDebug(
            "Broadcasting message edit {MessageId} to conversation {ConversationId}",
            message.Id, conversationId);

        await SendToActiveMembersAsync(conversationId, "MessageEdited", message);
    }

    public async Task BroadcastMessageDeletedAsync(string conversationId, string messageId)
    {
        _logger.LogDebug(
            "Broadcasting message deletion {MessageId} to conversation {ConversationId}",
            messageId, conversationId);

        await SendToActiveMembersAsync(conversationId, "MessageDeleted", messageId);
    }

    public async Task BroadcastConversationClosedAsync(string conversationId, string? decisionSpecId, string? concludedByUserName = null)
    {
        _logger.LogInformation(
            "Broadcasting conversation closed {ConversationId}, DecisionSpecId: {DecisionSpecId}",
            conversationId, decisionSpecId);

        await SendToActiveMembersAsync(conversationId, "ConversationClosed", new
        {
            ConversationId = conversationId,
            DeliveryId = _delivery?.Id,
            DecisionSpecId = decisionSpecId,
            ConcludedBy = concludedByUserName,
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    public async Task NotifyProjectChannelCreatedAsync(
        IEnumerable<string> memberUserIds,
        string conversationId,
        string projectId,
        string channelName,
        string createdByUserId)
    {
        if (!GlobalUniqueId.TryParse(projectId, out var projectKey)) return;
        using var scope = _scopeFactory.CreateScope();
        var work = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var project = await work.Repository<Project>().GetByIdAsync(projectKey);
        if (project is not { IsActive: true }) return;
        var current = await ProjectRealtimeAudience.ProjectReadersAsync(work, project.TenantId, projectKey, CancellationToken.None);
        var userIds = memberUserIds.Intersect(current.Select(user => user.ToString()), StringComparer.Ordinal).ToList();
        if (userIds.Count == 0)
        {
            return;
        }

        _logger.LogInformation(
            "Notifying project channel created {ConversationId} to {UserCount} users in project {ProjectId}",
            conversationId, userIds.Count, projectId);

        await _hubContext.Clients.Users(userIds).SendAsync("ProjectChannelCreated", new
        {
            ConversationId = conversationId,
            ProjectId = projectId,
            ChannelName = channelName,
            CreatedByUserId = createdByUserId,
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    public async Task NotifyDMConcludedAsync(IEnumerable<string> memberUserIds, string conversationId, string concludedByUserName)
    {
        var activeUserIds = await GetActiveMemberUserIdsAsync(conversationId).ConfigureAwait(false);
        var userIds = memberUserIds.Intersect(activeUserIds, StringComparer.Ordinal).ToList();
        if (userIds.Count == 0) return;
        _logger.LogInformation(
            "Notifying DM concluded {ConversationId} to {UserCount} users",
            conversationId, userIds.Count);

        await _hubContext.Clients.Users(userIds).SendAsync("DMConcluded", new
        {
            ConversationId = conversationId,
            DeliveryId = _delivery?.Id,
            ConcludedBy = concludedByUserName,
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    public async Task BroadcastMemberJoinedAsync(string conversationId, string userId, string displayName)
    {
        _logger.LogDebug(
            "Broadcasting member joined {UserId} to conversation {ConversationId}",
            userId, conversationId);

        await SendToActiveMembersAsync(conversationId, "MemberJoined", new
        {
            ConversationId = conversationId,
            UserId = userId,
            DisplayName = displayName,
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    public async Task BroadcastMemberRemovedAsync(string conversationId, string removedUserId, string removedUserName)
    {
        if (!GlobalUniqueId.TryParse(conversationId, out var id) || !GlobalUniqueId.TryParse(removedUserId, out var user)) return;

        _logger.LogDebug(
            "Broadcasting member removed {UserId} from conversation {ConversationId}",
            removedUserId, conversationId);

        using var scope = _scopeFactory.CreateScope();
        var work = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var conversation = await work.Repository<Conversation>().GetByIdAsync(id);
        if (conversation is not { IsActive: true }) return;
        var activeUserIds = await GetActiveMemberUserIdsAsync(work, conversation).ConfigureAwait(false);
        // An older outbox event must not evict a member who has since rejoined.
        if (activeUserIds.Contains(removedUserId, StringComparer.Ordinal)) return;

        var groupName = ProjectRealtimeAudience.ConversationGroup(id, conversation.ProjectId.HasValue, user);
        foreach (var connectionId in await _presenceTracker.GetConnectionIdsAsync(conversation.TenantId.ToString(), removedUserId))
        {
            await _hubContext.Groups.RemoveFromGroupAsync(connectionId, groupName).ConfigureAwait(false);
        }

        // The removed user still needs the existing notification to clean up their UI.
        var recipients = activeUserIds.Append(removedUserId).Distinct(StringComparer.Ordinal).ToList();
        await _hubContext.Clients.Users(recipients).SendAsync("MemberRemoved", new
        {
            ConversationId = conversationId,
            RemovedUserId = removedUserId,
            DeliveryId = _delivery?.Id,
            RemovedUserName = removedUserName,
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    private async Task SendToActiveMembersAsync(string conversationId, string eventName, object payload)
    {
        var recipients = await GetActiveMemberUserIdsAsync(conversationId).ConfigureAwait(false);
        if (recipients.Count == 0) return;
        await _hubContext.Clients.Users(recipients).SendAsync(eventName, payload).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<string>> GetActiveMemberUserIdsAsync(string conversationId)
    {
        if (!GlobalUniqueId.TryParse(conversationId, out var conversationGid))
        {
            return Array.Empty<string>();
        }

        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var conversation = await unitOfWork.Repository<Conversation>().GetByIdAsync(conversationGid);
        return conversation is { IsActive: true } ? await GetActiveMemberUserIdsAsync(unitOfWork, conversation) : [];
    }

    private static async Task<IReadOnlyList<string>> GetActiveMemberUserIdsAsync(IUnitOfWork unitOfWork, Conversation conversation)
    {
        var memberRepo = unitOfWork.Repository<ConversationMember>();
        var members = await memberRepo.FindAsync(
            m => m.ConversationId == conversation.Id && m.IsActive,
            CancellationToken.None).ConfigureAwait(false);

        var users = members.Select(member => member.UserId).Distinct();
        if (conversation.ProjectId is { } projectId)
        {
            var authorized = await ProjectRealtimeAudience.ProjectReadersAsync(unitOfWork, conversation.TenantId, projectId, CancellationToken.None);
            users = users.Intersect(authorized);
        }
        return users.Select(user => user.ToString()).ToArray();
    }
}
