using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Api.Authorization;
using Sddp.Domain.Entities;
using Sddp.Api.Services;
using StackExchange.Redis;

namespace Sddp.Api.Hubs;

/// <summary>
/// Real-time Conversation communication hub
/// REQ-03.2: real-time message broadcast
/// </summary>
[Authorize]
public class ConversationHub : Hub
{
    private readonly ILogger<ConversationHub> _logger;
    private readonly IPresenceTracker _presenceTracker;
    private readonly IServiceScopeFactory _scopeFactory;

    public ConversationHub(
        ILogger<ConversationHub> logger,
        IPresenceTracker presenceTracker,
        IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _presenceTracker = presenceTracker;
        _scopeFactory = scopeFactory;
    }

    /// <summary>
    /// Handles connection start and begins presence tracking
    /// </summary>
    public override async Task OnConnectedAsync()
    {
        var userId = GetUserId();
        if (userId is not null)
        {
            var tenant = GetTenantId().ToString();
            await Groups.AddToGroupAsync(Context.ConnectionId, "presence:" + tenant);
            var isFirstConnection = await _presenceTracker.UserConnectedAsync(tenant, userId, Context.ConnectionId);

            // Notify other users only when this is the first active connection
            if (isFirstConnection)
            {
                await NotifyTenantAsync("UserOnline", new
                {
                    UserId = userId,
                    Timestamp = DateTimeOffset.UtcNow
                });
            }

            // Send the full online-user list to the current caller
            await Clients.Caller.SendAsync("PresenceState", new
            {
                OnlineUserIds = await _presenceTracker.GetOnlineUsersAsync(GetTenantId().ToString()),
                Timestamp = DateTimeOffset.UtcNow
            });

            _logger.LogInformation(
                "User {UserId} connected (first={IsFirst})",
                userId, isFirstConnection);
        }

        await base.OnConnectedAsync();
    }

    /// <summary>
    /// Joins a conversation (group membership)
    /// </summary>
    public async Task JoinConversation(string conversationId)
    {
        await ChangeConversationSubscriptionAsync(conversationId, join: true);
    }

    /// <summary>
    /// Leaves a conversation (group removal)
    /// </summary>
    public async Task LeaveConversation(string conversationId)
    {
        await ChangeConversationSubscriptionAsync(conversationId, join: false);
    }

    /// <summary>
    /// Broadcasts that typing has started
    /// </summary>
    public Task StartTyping(string conversationId) => SendTypingAsync(conversationId, true);

    /// <summary>
    /// Broadcasts that typing has stopped
    /// </summary>
    public Task StopTyping(string conversationId) => SendTypingAsync(conversationId, false);

    private async Task ChangeConversationSubscriptionAsync(string conversationId, bool join)
    {
        var userId = GetUserId() ?? throw new HubException("User not authenticated");
        var user = GlobalUniqueId.Parse(userId);
        using var scope = _scopeFactory.CreateScope();
        var work = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        Conversation conversation;
        try
        {
            conversation = await ReadAuthorizedConversationAsync(scope.ServiceProvider, work, conversationId, user);
        }
        catch (HubException) when (!join && GlobalUniqueId.TryParse(conversationId, out var formerId))
        {
            // Leaving cleans up this caller's own connection even when access has since ended.
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, ProjectRealtimeAudience.ConversationGroup(formerId, false, user));
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, ProjectRealtimeAudience.ConversationGroup(formerId, true, user));
            return;
        }
        var group = ProjectRealtimeAudience.ConversationGroup(conversation.Id, conversation.ProjectId.HasValue, user);
        if (join)
            await Groups.AddToGroupAsync(Context.ConnectionId, group);
        else
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, group);
        await SendConversationPresenceAsync(work, conversation, user, join ? "UserJoined" : "UserLeft",
            new { UserId = userId, Timestamp = DateTimeOffset.UtcNow });
    }

    private async Task SendTypingAsync(string conversationId, bool isTyping)
    {
        if (GetUserId() is not { } userId) return;
        var user = GlobalUniqueId.Parse(userId);
        using var scope = _scopeFactory.CreateScope();
        var work = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var conversation = await ReadAuthorizedConversationAsync(scope.ServiceProvider, work, conversationId, user);
        await SendConversationPresenceAsync(work, conversation, user, "UserTyping", new
        {
            UserId = userId,
            IsTyping = isTyping,
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    private async Task<Conversation> ReadAuthorizedConversationAsync(IServiceProvider services,
        IUnitOfWork work, string conversationId, GlobalUniqueId user)
    {
        if (!GlobalUniqueId.TryParse(conversationId, out var id)) throw new HubException("Invalid conversation ID");
        var tenant = GetTenantId();
        var ct = Context.ConnectionAborted;
        var conversation = await work.Repository<Conversation>().GetByIdAsync(id, ct);
        if (conversation is not { IsActive: true } || conversation.TenantId != tenant)
            throw new HubException("Conversation not found");

        if (conversation.ProjectId is { } project &&
            await ProjectRealtimeAudience.CountProjectMembershipsAsync(work, project, user, ct) == 0 &&
            !await ProjectRealtimeAudience.IsTenantAdminAsync(services.GetRequiredService<IScopedAuthorizationService>(), tenant, user, ct))
            throw new HubException("Conversation not found");

        if (conversation.Visibility != ConversationVisibility.Public &&
            !(await work.Repository<ConversationMember>().FindAsync(
                member => member.ConversationId == id && member.UserId == user && member.IsActive, ct)).Any())
            throw new HubException("Access denied: not a member of this conversation");

        return conversation;
    }

    private async Task SendConversationPresenceAsync(IUnitOfWork work, Conversation conversation,
        GlobalUniqueId actor, string method, object payload)
    {
        var ct = Context.ConnectionAborted;
        if (conversation.ProjectId is not { } projectId)
        {
            await Clients.OthersInGroup(GetGroupName(conversation.Id.ToString())).SendAsync(method, payload, ct);
            return;
        }

        var allowed = await ProjectRealtimeAudience.ProjectReadersAsync(work, conversation.TenantId, projectId, ct);
        IEnumerable<GlobalUniqueId> recipients = allowed;
        if (conversation.Visibility != ConversationVisibility.Public)
        {
            var members = await work.Repository<ConversationMember>().FindAsync(
                member => member.ConversationId == conversation.Id && member.IsActive, ct);
            recipients = recipients.Intersect(members.Select(member => member.UserId));
        }
        var groups = recipients.Where(user => user != actor)
            .Select(user => ProjectRealtimeAudience.ConversationGroup(conversation.Id, true, user)).ToArray();
        if (groups.Length != 0) await Clients.Groups(groups).SendAsync(method, payload, ct);
    }

    /// <summary>
    /// Handles disconnection and stops presence tracking
    /// </summary>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = GetUserId();
        if (userId is not null)
        {
            var isLastConnection = await _presenceTracker.UserDisconnectedAsync(GetTenantId().ToString(), userId, Context.ConnectionId);

            // Notify others when the final connection closes
            if (isLastConnection)
            {
                await NotifyTenantAsync("UserOffline", new
                {
                    UserId = userId,
                    Timestamp = DateTimeOffset.UtcNow
                });
            }

            _logger.LogInformation(
                "User {UserId} disconnected (last={IsLast}). Exception: {Exception}",
                userId, isLastConnection, exception?.Message);
        }

        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>
    /// Returns the online-user list (typically called after reconnect)
    /// </summary>
    public async Task GetOnlineUsers()
    {
        await Clients.Caller.SendAsync("PresenceState", new
        {
            OnlineUserIds = await _presenceTracker.GetOnlineUsersAsync(GetTenantId().ToString()),
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    private Task NotifyTenantAsync(string method, object payload) =>
        Clients.OthersInGroup("presence:" + GetTenantId()).SendAsync(method, payload);

    /// <summary>
    /// Sends a conversation invitation (Owner/Moderator -> target user)
    /// </summary>
    public async Task SendInvitation(string conversationId, string targetUserId, string conversationName)
    {
        var userId = GetUserId();
        if (userId is null)
            throw new HubException("User not authenticated");

        if (!GlobalUniqueId.TryParse(conversationId, out var convId))
            throw new HubException("Invalid conversation ID");

        if (!GlobalUniqueId.TryParse(targetUserId, out var targetUid))
            throw new HubException("Invalid target user ID");

        var tenantId = GetTenantId();
        var uid = GlobalUniqueId.Parse(userId);
        var cancellationToken = Context.ConnectionAborted;

        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var conversationRepo = unitOfWork.Repository<Conversation>();
        var memberRepo = unitOfWork.Repository<ConversationMember>();
        var userRepo = unitOfWork.Repository<User>();

        // 1. Verify that the conversation exists, matches the tenant, and is active
        var conversation = await conversationRepo.GetByIdAsync(convId, cancellationToken);
        if (conversation is null || conversation.TenantId != tenantId || !conversation.IsActive)
        {
            throw new HubException("Conversation not found");
        }

        // 2. Verify that the requester is an owner or moderator
        var senderMembers = await memberRepo.FindAsync(
            m => m.ConversationId == convId && m.UserId == uid && m.IsActive,
            cancellationToken);
        var sender = senderMembers.FirstOrDefault();
        if (sender is null || !sender.Role.CanManageMembers())
        {
            throw new HubException("Only owners and moderators can send invitations");
        }

        // 3. Verify that the target user exists
        var targetUser = await userRepo.GetByIdAsync(targetUid, cancellationToken);
        if (targetUser is null || !targetUser.IsActive)
        {
            throw new HubException("Target user not found");
        }

        _logger.LogInformation(
            "User {UserId} sending invitation to {TargetUserId} for conversation {ConversationId}",
            userId, targetUserId, conversationId);

        await EnsureInvitationUserAsync(unitOfWork, conversation, uid, cancellationToken);
        await EnsureInvitationUserAsync(unitOfWork, conversation, targetUid, cancellationToken);
        var redis = scope.ServiceProvider.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var prefix = scope.ServiceProvider.GetRequiredService<RedisCacheKeyPrefix>();
        await redis.StringSetAsync(
            InvitationKey(prefix, tenantId, convId, targetUid, uid), "pending", TimeSpan.FromMinutes(10));

        var projectIdStr = conversation.ProjectId?.ToString();

        await Clients.User(targetUid.ToString()).SendAsync("ConversationInvitation", new
        {
            ConversationId = conversationId,
            ConversationName = conversation.Name,
            InviterUserId = userId,
            InviterName = Context.User?.FindFirst("name")?.Value ?? "Unknown",
            ProjectId = projectIdStr,
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    /// <summary>
    /// Handles an invitation response (accept/reject)
    /// When accepted, the server also adds the member
    /// </summary>
    public async Task RespondToInvitation(string conversationId, string inviterUserId, bool accepted)
    {
        var userId = GetUserId();
        if (userId is null)
            throw new HubException("User not authenticated");

        if (!GlobalUniqueId.TryParse(conversationId, out var convId))
            throw new HubException("Invalid conversation ID");

        if (!GlobalUniqueId.TryParse(inviterUserId, out var inviterUid))
            throw new HubException("Invalid inviter user ID");

        var tenantId = GetTenantId();
        var responderName = Context.User?.FindFirst("name")?.Value ?? "Unknown";
        var uid = GlobalUniqueId.Parse(userId);

        // Verify that the conversation exists, matches the tenant, and is active
        var cancellationToken = Context.ConnectionAborted;
        using var outerScope = _scopeFactory.CreateScope();
        var outerUnitOfWork = outerScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var conversationRepo = outerUnitOfWork.Repository<Conversation>();
        var memberRepo = outerUnitOfWork.Repository<ConversationMember>();

        var conversation = await conversationRepo.GetByIdAsync(convId, cancellationToken);
        if (conversation is null || conversation.TenantId != tenantId || !conversation.IsActive)
        {
            throw new HubException("Conversation not found");
        }

        // Verify that the inviter is still an active member
        var inviterMembers = await memberRepo.FindAsync(
            m => m.ConversationId == convId && m.UserId == inviterUid && m.IsActive,
            cancellationToken);
        if (!inviterMembers.Any(member => member.Role.CanManageMembers()))
        {
            throw new HubException("Invitation is no longer valid");
        }

        // The tuple is issued only by SendInvitation. Atomic DEL gives concurrent replies
        // one winner and consumes declines too; neither a guessed inviter nor a replay can join.
        var redis = outerScope.ServiceProvider.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var prefix = outerScope.ServiceProvider.GetRequiredService<RedisCacheKeyPrefix>();
        if (!await redis.KeyDeleteAsync(InvitationKey(prefix, tenantId, convId, uid, inviterUid)))
        {
            throw new HubException("Invitation is no longer valid");
        }

        await EnsureInvitationUserAsync(outerUnitOfWork, conversation, inviterUid, cancellationToken);
        await EnsureInvitationUserAsync(outerUnitOfWork, conversation, uid, cancellationToken);

        _logger.LogInformation(
            "User {UserId} responded to invitation for {ConversationId}: accepted={Accepted}",
            userId, conversationId, accepted);

        // Add the member when the invitation is accepted
        if (accepted)
        {
            // Search including inactive members so previously removed members can be reactivated
            var allExisting = await memberRepo.FindIncludingInactiveAsync(
                m => m.ConversationId == convId && m.UserId == uid,
                cancellationToken);

            var existingMember = allExisting.FirstOrDefault();
            if (existingMember is not null && !existingMember.IsActive)
            {
                // Reactivate a previously removed member
                existingMember.Activate();
                await outerUnitOfWork.SaveChangesAsync(cancellationToken);
            }
            else if (existingMember is null)
            {
                // Add a new member
                var member = new ConversationMember(
                    convId, uid, ConversationMemberRole.Member, ParticipantType.Human);
                await memberRepo.AddAsync(member, cancellationToken);
                await outerUnitOfWork.SaveChangesAsync(cancellationToken);
            }
            // else: already an active member, ignore

            // Add all accepter connections to the SignalR group so they receive real-time messages
            var groupName = ProjectRealtimeAudience.ConversationGroup(convId, conversation.ProjectId.HasValue, uid);
            var acceptorConnections = await _presenceTracker.GetConnectionIdsAsync(tenantId.ToString(), userId);
            foreach (var connId in acceptorConnections)
            {
                await Groups.AddToGroupAsync(connId, groupName);
            }

            // Group membership can outlive authorization until the removal outbox is delivered.
            var activeMembers = await memberRepo.FindAsync(
                m => m.ConversationId == convId && m.IsActive, cancellationToken);
            var recipients = activeMembers.Select(member => member.UserId).Distinct();
            if (conversation.ProjectId is { } projectId)
            {
                var authorized = await ProjectRealtimeAudience.ProjectReadersAsync(outerUnitOfWork, tenantId, projectId, cancellationToken);
                recipients = recipients.Intersect(authorized);
            }
            await Clients.Users(recipients.Select(user => user.ToString()).ToArray()).SendAsync("MemberJoined", new
            {
                ConversationId = conversationId,
                UserId = userId,
                UserName = responderName,
                Timestamp = DateTimeOffset.UtcNow
            });
        }

        await Clients.User(inviterUid.ToString()).SendAsync("InvitationResponse", new
        {
            ConversationId = conversationId,
            ResponderUserId = userId,
            ResponderName = responderName,
            Accepted = accepted,
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    #region Helper Methods

    private static RedisKey InvitationKey(
        RedisCacheKeyPrefix prefix, GlobalUniqueId tenantId, GlobalUniqueId conversationId,
        GlobalUniqueId recipientId, GlobalUniqueId inviterId) =>
        $"{prefix.Value}conversation:invitation:{tenantId}:{conversationId}:{recipientId}:{inviterId}";

    private static async Task EnsureInvitationUserAsync(
        IUnitOfWork unitOfWork, Conversation conversation, GlobalUniqueId userId,
        CancellationToken cancellationToken)
    {
        var user = await unitOfWork.Repository<User>().GetByIdAsync(userId, cancellationToken);
        var roles = await unitOfWork.Repository<UserRole>().FindAsync(
            role => role.UserId == userId && role.TenantId == conversation.TenantId && role.IsActive,
            cancellationToken);
        if (user is null || !user.IsActive || user.IsAI || !roles.Any())
        {
            throw new HubException("Invitation is no longer valid");
        }

        if (conversation.ProjectId is { } projectId)
        {
            var members = await unitOfWork.Repository<ProjectMember>().FindAsync(
                member => member.ProjectId == projectId && member.UserId == userId && member.IsActive,
                cancellationToken);
            if (!members.Any())
            {
                throw new HubException("Invitation is no longer valid");
            }
        }
    }

    private string? GetUserId()
    {
        return Context.User?.FindFirst("sub")?.Value
            ?? Context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
    }

    private GlobalUniqueId GetTenantId()
    {
        var tenantClaim = Context.User?.FindFirst("tenant_id")?.Value;
        if (string.IsNullOrEmpty(tenantClaim) || !GlobalUniqueId.TryParse(tenantClaim, out var tenantId))
            throw new HubException("Invalid tenant context");
        return tenantId;
    }

    private static string GetGroupName(string conversationId)
    {
        // GUID spelling must not create a second group that server-side removal cannot find.
        var canonicalId = GlobalUniqueId.TryParse(conversationId, out var id) ? id.ToString() : conversationId;
        return $"conversation:{canonicalId}";
    }

    #endregion
}

/// <summary>
/// ConversationHub client interface (for typed hubs)
/// </summary>
public interface IConversationHubClient
{
    Task NewMessage(MessageDto message);
    Task MessageEdited(MessageDto message);
    Task MessageDeleted(string messageId);
    Task UserJoined(object payload);
    Task UserLeft(object payload);
    Task UserTyping(object payload);
    Task ConversationClosed(object payload);
    Task DMConcluded(object payload);
    Task UserOnline(object payload);
    Task UserOffline(object payload);
    Task PresenceState(object payload);
    Task ProjectChannelCreated(object payload);
    Task ConversationInvitation(object payload);
    Task InvitationResponse(object payload);
}
