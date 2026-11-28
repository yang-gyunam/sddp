using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Domain.Entities;
using Sddp.Infrastructure.Persistence.Contexts;

namespace Sddp.Infrastructure.Services;

/// <summary>
/// Computes conversation list aggregates with grouped queries instead of loading message rows.
///
/// The latest time, the latest message id and the unread count of a conversation come from one
/// statement, so they describe the same moment: a message that arrives (or is deleted) while the
/// list is built shows up in all three or in none. Unread messages are summed per group against each
/// conversation's own read time, and the group is joined back to its latest message. Conversations
/// are processed in bounded batches; a batch is one statement. Conversation ids are compared as Guid: Npgsql cannot map a list of nullable
/// GlobalUniqueId to an array parameter.
/// </summary>
public sealed class ConversationMessageStats(SddpDbContext db) : IConversationMessageStats
{
    private const int BatchSize = 200;

    public Task<IReadOnlyDictionary<GlobalUniqueId, ConversationMessageStat>> GetAsync(
        IReadOnlyCollection<GlobalUniqueId> conversationIds,
        IReadOnlyDictionary<GlobalUniqueId, DateTimeOffset?> lastReadAt,
        CancellationToken cancellationToken = default)
        => ReadAsync(conversationIds, lastReadAt, withLastMessage: false, cancellationToken);

    public Task<IReadOnlyDictionary<GlobalUniqueId, ConversationMessageStat>> GetWithLastMessageAsync(
        IReadOnlyCollection<GlobalUniqueId> conversationIds,
        IReadOnlyDictionary<GlobalUniqueId, DateTimeOffset?> lastReadAt,
        CancellationToken cancellationToken = default)
        => ReadAsync(conversationIds, lastReadAt, withLastMessage: true, cancellationToken);

    private async Task<IReadOnlyDictionary<GlobalUniqueId, ConversationMessageStat>> ReadAsync(
        IReadOnlyCollection<GlobalUniqueId> conversationIds,
        IReadOnlyDictionary<GlobalUniqueId, DateTimeOffset?> lastReadAt,
        bool withLastMessage,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        ArgumentNullException.ThrowIfNull(lastReadAt);
        var stats = new Dictionary<GlobalUniqueId, ConversationMessageStat>();
        foreach (var batch in conversationIds.Distinct().Chunk(BatchSize))
        {
            var ids = batch.Select(id => id.ToGuid()).ToList();
            var cutoffs = batch
                .Select(id => (Id: id.ToGuid(), ReadAt: lastReadAt.TryGetValue(id, out var at) ? at : null))
                .Where(entry => entry.ReadAt.HasValue)
                .Select(entry => new Cutoff(entry.Id, Timestamp.FromDateTimeOffset(entry.ReadAt!.Value)))
                .ToList();
            var batchMessages = db.Messages.AsNoTracking()
                .Where(m => m.ConversationId.HasValue && ids.Contains((Guid)m.ConversationId.Value) && m.IsActive);
            var aggregates = batchMessages
                .GroupBy(m => m.ConversationId)
                .Select(Aggregate(cutoffs));
            // The latest message is found by joining each group back to the same batch of messages on
            // (conversation, latest time). The time equality lets PostgreSQL hash the groups once, so the
            // cost stays linear in the batch. A correlated "newest row of this group" lookup instead
            // carried an IS NULL branch for the nullable conversation column, which defeated the index
            // and rescanned the batch once per conversation. Messages sharing the latest time all come
            // back; the id decides. The preview columns come from the same join when asked for, so a
            // later edit or arrival cannot pair a newer body with an older badge.
            var joined =
                from aggregate in aggregates
                join message in batchMessages
                    on new { Conversation = aggregate.Id, At = aggregate.Last }
                    equals new { Conversation = message.ConversationId, At = message.CreatedAt }
                select new { aggregate, message };
            var rows = withLastMessage
                ? await joined.Select(row => new Latest
                {
                    Conversation = row.aggregate.Id, Last = row.aggregate.Last, Unread = row.aggregate.Unread, MessageId = row.message.Id,
                    SenderId = row.message.SenderId, Type = row.message.Type, Content = row.message.Content,
                    References = row.message.References, ReplyToId = row.message.ReplyToId, IsEdited = row.message.IsEdited,
                    UpdatedAt = row.message.UpdatedAt,
                }).ToListAsync(cancellationToken).ConfigureAwait(false)
                : await joined.Select(row => new Latest
                {
                    Conversation = row.aggregate.Id, Last = row.aggregate.Last, Unread = row.aggregate.Unread, MessageId = row.message.Id,
                }).ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var conversation in rows.GroupBy(row => row.Conversation!.Value))
            {
                var latest = conversation.MaxBy(row => row.MessageId.ToGuid())!;
                var preview = withLastMessage
                    ? new ConversationMessagePreview(latest.MessageId, latest.SenderId, latest.Type, latest.Content,
                        latest.References, latest.ReplyToId, latest.IsEdited, latest.Last.ToDateTimeOffset(), latest.UpdatedAt.ToDateTimeOffset())
                    : null;
                stats[conversation.Key] = new ConversationMessageStat(latest.Last.ToDateTimeOffset(), latest.Unread, latest.MessageId, preview);
            }
        }
        return stats;
    }

    private static Expression<Func<IGrouping<GlobalUniqueId?, Message>, Row>> Aggregate(IReadOnlyCollection<Cutoff> cutoffs)
    {
        Expression<Func<IGrouping<GlobalUniqueId?, Message>, Row>> template = g => new Row
        {
            Id = g.Key,
            Last = g.Max(m => m.CreatedAt),
            Unread = g.Sum(m => IsUnread(m) ? 1 : 0),
        };
        return (Expression<Func<IGrouping<GlobalUniqueId?, Message>, Row>>)new UnreadExpander(cutoffs).Visit(template);
    }

    /// <summary>Placeholder replaced by <see cref="UnreadExpander"/>; never executed.</summary>
    private static bool IsUnread(Message message) => throw new InvalidOperationException(nameof(IsUnread));

    /// <summary>
    /// IsUnread(m) becomes: (read conversations do not contain m's) OR
    /// (conversation = c1 AND created_at &gt; t1) OR (conversation = c2 AND created_at &gt; t2) ...
    /// </summary>
    private sealed class UnreadExpander(IReadOnlyCollection<Cutoff> cutoffs) : ExpressionVisitor
    {
        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (node.Method.Name != nameof(IsUnread) || node.Method.DeclaringType != typeof(ConversationMessageStats))
                return base.VisitMethodCall(node);
            var message = node.Arguments[0];
            var conversationGuid = Expression.Convert(Expression.Property(
                Expression.Property(message, nameof(Message.ConversationId)), nameof(Nullable<GlobalUniqueId>.Value)), typeof(Guid));
            var createdAt = Expression.Property(message, nameof(Message.CreatedAt));
            // Closure-backed values become SQL parameters rather than inlined constants.
            var readIds = Expression.Property(Expression.Constant(new ReadSet(cutoffs.Select(c => c.Id).ToList())), nameof(ReadSet.Ids));
            Expression unread = Expression.Not(Expression.Call(readIds, typeof(List<Guid>).GetMethod(nameof(List<Guid>.Contains))!, conversationGuid));
            foreach (var cutoff in cutoffs)
            {
                var target = Expression.Constant(cutoff);
                unread = Expression.OrElse(unread, Expression.AndAlso(
                    Expression.Equal(conversationGuid, Expression.Property(target, nameof(Cutoff.Id))),
                    Expression.GreaterThan(createdAt, Expression.Property(target, nameof(Cutoff.At)))));
            }
            return unread;
        }
    }

    private sealed class Row
    {
        public GlobalUniqueId? Id { get; init; }
        public Timestamp Last { get; init; }
        public int Unread { get; init; }
    }

    private sealed class Latest
    {
        public GlobalUniqueId? Conversation { get; init; }
        public Timestamp Last { get; init; }
        public int Unread { get; init; }
        public GlobalUniqueId MessageId { get; init; }
        public GlobalUniqueId SenderId { get; init; }
        public MessageType Type { get; init; }
        public string Content { get; init; } = string.Empty;
        public string[] References { get; init; } = [];
        public GlobalUniqueId? ReplyToId { get; init; }
        public bool IsEdited { get; init; }
        public Timestamp UpdatedAt { get; init; }
    }

    private sealed record Cutoff(Guid Id, Timestamp At);

    private sealed record ReadSet(List<Guid> Ids);
}
