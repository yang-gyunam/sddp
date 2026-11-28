using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sddp.Domain.Entities;
using Sddp.Abstractions.ValueObjects;
using Sddp.Infrastructure.Persistence.Contexts;
using Sddp.Infrastructure.Persistence.Projections;

namespace Sddp.Infrastructure.Persistence.Outbox;

/// <summary>
/// Outbox message
/// </summary>
public class OutboxProcessor : IOutboxProcessor
{
    private readonly SddpDbContext _context;
    private readonly ILogger<OutboxProcessor> _logger;
    private readonly IOutboxMessageHandler _messageHandler;
    private readonly OutboxDeferrals _deferrals;

    /// <param name="deferrals">
    /// The process-wide lease registry. Hosts register it as a singleton; without it each processor
    /// keeps its own, which only covers that one instance.
    /// </param>
    public OutboxProcessor(
        SddpDbContext context,
        ILogger<OutboxProcessor> logger,
        IOutboxMessageHandler messageHandler,
        OutboxDeferrals? deferrals = null)
    {
        _context = context;
        _logger = logger;
        _messageHandler = messageHandler;
        _deferrals = deferrals ?? new OutboxDeferrals(TimeProvider.System);
    }

    public async Task ProcessPendingMessagesAsync(CancellationToken cancellationToken = default)
    {
        var deferred = _deferrals.Active();
        var messages = await (_context.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.IsActive && m.RetryCount == 0 && !deferred.Contains(m.Id))
            .OrderBy(m => m.CreatedAt)
            .Take(100)
            .ToListAsync(cancellationToken)).ConfigureAwait(false);

        foreach (var message in messages)
        {
            await (ProcessMessageAsync(message, cancellationToken)).ConfigureAwait(false);
        }
    }

    public async Task RetryFailedMessagesAsync(CancellationToken cancellationToken = default)
    {
        var retryBefore = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow.AddMinutes(-1));
        var deferred = _deferrals.Active();
        var messages = await (_context.OutboxMessages
            .Where(m => m.ProcessedAt == null
                && m.IsActive
                && !deferred.Contains(m.Id)
                && m.RetryCount > 0
                && m.RetryCount < OutboxMessage.MaxRetryCount
                && m.UpdatedAt <= retryBefore)
            .OrderBy(m => m.CreatedAt)
            .Take(50)
            .ToListAsync(cancellationToken)).ConfigureAwait(false);

        foreach (var message in messages)
        {
            await (ProcessMessageAsync(message, cancellationToken)).ConfigureAwait(false);
        }
    }

    private async Task ProcessMessageAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await (_messageHandler.HandleAsync(message, cancellationToken)).ConfigureAwait(false);
            message.MarkAsProcessed();
            _deferrals.Release(message.Id);
        }
        catch (OutboxDeferredException)
        {
            // The durable event remains pending until its background consumer acknowledges it. The
            // lease keeps it out of the next batches so it does not hold a slot on every poll.
            _deferrals.Defer(message.Id);
            return;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            message.RecordFailure(ex.Message);
            _logger.LogWarning(
                ex,
                "Failed to process outbox message {MessageId}. Retry count: {RetryCount}",
                message.Id, message.RetryCount);
        }

        await (_context.SaveChangesAsync(cancellationToken)).ConfigureAwait(false);
        if (message.IsProcessed)
            _logger.LogInformation("Outbox message {MessageId} processed successfully. EventType: {EventType}",
                message.Id, message.EventType);
        else if (!message.CanRetry)
            _logger.LogError("Outbox message {MessageId} exhausted {RetryCount} attempts. EventType: {EventType}",
                message.Id, message.RetryCount, message.EventType);
    }
}

/// <summary>
/// Outbox message
/// </summary>
public interface IOutboxMessageHandler
{
    Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken = default);
}

/// <summary>
/// Outbox message (Projection Dispatcher)
/// </summary>
public class ProjectionOutboxMessageHandler : IOutboxMessageHandler
{
    private readonly IProjectionDispatcher _projectionDispatcher;
    private readonly ILogger<ProjectionOutboxMessageHandler> _logger;

    public ProjectionOutboxMessageHandler(
        IProjectionDispatcher projectionDispatcher,
        ILogger<ProjectionOutboxMessageHandler> logger)
    {
        _projectionDispatcher = projectionDispatcher;
        _logger = logger;
    }

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug(
            "Dispatching outbox message to projections. EventType: {EventType}, AggregateType: {AggregateType}, AggregateId: {AggregateId}",
            message.EventType, message.AggregateType, message.AggregateId);

        await (_projectionDispatcher.DispatchAsync(message.EventType, message.Payload, cancellationToken)).ConfigureAwait(false);
    }
}

/// <summary>A durable event was accepted for background work but has not completed yet.</summary>
public sealed class OutboxDeferredException : Exception
{
    public OutboxDeferredException() : base("OUTBOX_WORK_PENDING") { }
}
