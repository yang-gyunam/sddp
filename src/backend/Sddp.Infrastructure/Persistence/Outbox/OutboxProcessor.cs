using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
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
    private readonly OutboxDeliveryContext _delivery;

    /// <param name="deferrals">
    /// The process-wide lease registry. Hosts register it as a singleton; without it each processor
    /// keeps its own, which only covers that one instance.
    /// </param>
    public OutboxProcessor(
        SddpDbContext context,
        ILogger<OutboxProcessor> logger,
        IOutboxMessageHandler messageHandler,
        OutboxDeferrals? deferrals = null,
        OutboxDeliveryContext? delivery = null)
    {
        _context = context;
        _delivery = delivery ?? new OutboxDeliveryContext();
        _logger = logger;
        _messageHandler = messageHandler;
        _deferrals = deferrals ?? new OutboxDeferrals(TimeProvider.System);
    }

    public Task ProcessPendingMessagesAsync(CancellationToken cancellationToken = default) =>
        ProcessBatchAsync(m => m.ProcessedAt == null && m.IsActive && m.RetryCount == 0, 100, cancellationToken);

    public Task RetryFailedMessagesAsync(CancellationToken cancellationToken = default)
    {
        var retryBefore = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow.AddMinutes(-1));
        return ProcessBatchAsync(m => m.ProcessedAt == null && m.IsActive && m.RetryCount > 0
            && m.RetryCount < OutboxMessage.MaxRetryCount && m.UpdatedAt <= retryBefore, 50, cancellationToken);
    }

    private async Task ProcessBatchAsync(Expression<Func<OutboxMessage, bool>> eligible, int limit,
        CancellationToken cancellationToken)
    {
        var deferred = _deferrals.Active();
        var candidates = _context.OutboxMessages.Where(eligible).Where(m => !deferred.Contains(m.Id))
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).Take(limit);
        if (!_context.Database.IsNpgsql())
        {
            foreach (var row in await candidates.ToListAsync(cancellationToken))
                await ProcessMessageAsync(row, cancellationToken);
            return;
        }

        // A candidate is only owned after the lock and eligibility check succeed.
        var ids = await candidates.Select(m => m.Id).ToListAsync(cancellationToken);
        foreach (var id in ids)
        {
            var dispatched = false;
            await _context.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
            {
                // An external notification may already have been sent. Leave ambiguous
                // completion to the next poll rather than replaying the handler inside EF.
                if (dispatched)
                    throw new InvalidOperationException($"Outbox dispatch outcome is uncertain for {id}.");

                await using var transaction = await _context.Database.BeginTransactionAsync(ct);
                var wasTracked = _context.OutboxMessages.Local.FindEntry(id) != null;
                var row = await _context.OutboxMessages.FromSqlInterpolated(
                    $"SELECT * FROM outbox_messages WHERE id = {id.ToGuid()} FOR UPDATE SKIP LOCKED")
                    .Where(eligible).SingleOrDefaultAsync(ct);
                if (row is null) return;
                if (wasTracked) await _context.Entry(row).ReloadAsync(ct);
                await transaction.CreateSavepointAsync("outbox_handler", ct);
                dispatched = true;
                await ProcessMessageAsync(row, ct, transaction);
                await transaction.CommitAsync(ct);
            }, cancellationToken);
        }
    }

    private async Task ProcessMessageAsync(OutboxMessage message, CancellationToken cancellationToken,
        IDbContextTransaction? transaction = null)
    {
        _delivery.Id = message.Id.ToString();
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
            // A failed SQL command aborts a PostgreSQL transaction. Keep the row
            // lock acquired before the savepoint while recording the retry.
            if (transaction is not null)
                await transaction.RollbackToSavepointAsync("outbox_handler", cancellationToken);
            message.RecordFailure(ex.Message);
            _logger.LogWarning(
                ex,
                "Failed to process outbox message {MessageId}. Retry count: {RetryCount}",
                message.Id, message.RetryCount);
        }

        finally
        {
            _delivery.Id = null;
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

/// <summary>Identity of the durable row currently dispatched in this worker scope.</summary>
public sealed class OutboxDeliveryContext
{
    public string? Id { get; internal set; }
}
