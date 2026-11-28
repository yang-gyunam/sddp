using Sddp.Abstractions.Enums;
using Sddp.Abstractions.ValueObjects;

namespace Sddp.Abstractions.Interfaces;

/// <summary>
/// Per-conversation message aggregates for conversation lists, computed by the database.
///
/// The list, unread, starred and direct-message queries need only the latest message time and the
/// unread count of each conversation. Loading every active message of every listed conversation to
/// count them in memory made those requests grow with the total message history.
/// </summary>
public interface IConversationMessageStats
{
    /// <summary>
    /// Aggregates the active messages of <paramref name="conversationIds"/>. A conversation with a
    /// read time counts its messages created after it as unread; one without a read time (absent
    /// or null) counts all of them. Conversations without active messages are absent from the result;
    /// callers treat them as <see cref="ConversationMessageStat.Empty"/>.
    /// </summary>
    Task<IReadOnlyDictionary<GlobalUniqueId, ConversationMessageStat>> GetAsync(
        IReadOnlyCollection<GlobalUniqueId> conversationIds,
        IReadOnlyDictionary<GlobalUniqueId, DateTimeOffset?> lastReadAt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// <see cref="GetAsync"/> plus the latest message itself, read in the same statement so its body
    /// and edit state belong to the same moment as the time and unread count.
    /// </summary>
    Task<IReadOnlyDictionary<GlobalUniqueId, ConversationMessageStat>> GetWithLastMessageAsync(
        IReadOnlyCollection<GlobalUniqueId> conversationIds,
        IReadOnlyDictionary<GlobalUniqueId, DateTimeOffset?> lastReadAt,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The latest active message time and id (null when there is none) and the unread count, all read
/// from one statement so they agree with each other.
/// </summary>
public sealed record ConversationMessageStat(DateTimeOffset? LastMessageAt, int UnreadCount,
    GlobalUniqueId? LastMessageId = null, ConversationMessagePreview? LastMessage = null)
{
    public static ConversationMessageStat Empty { get; } = new(null, 0);
}

/// <summary>The latest message as a list preview shows it; only from GetWithLastMessageAsync.</summary>
public sealed record ConversationMessagePreview(GlobalUniqueId Id, GlobalUniqueId SenderId, MessageType Type, string Content,
    string[] References, GlobalUniqueId? ReplyToId, bool IsEdited, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
