using System.Collections.Concurrent;
using Sddp.Abstractions.ValueObjects;

namespace Sddp.Infrastructure.Persistence.Outbox;

/// <summary>
/// Outbox rows a handler deferred to background work, each with the time after which it is offered again.
///
/// A deferred row stays pending until its job settles it, so without a lease it is fetched on every
/// poll. A hundred slow rows at the front of the oldest-first batch then hold every slot, and newer
/// notifications and timeline events wait behind them. While the lease is active the processor skips
/// the row; when it expires the handler is offered the row again and either finds its job still queued
/// (and defers again) or schedules it anew. The lease lives in process memory on purpose: a restart
/// clears it together with the in-memory Quartz store, so every unfinished row is rescheduled at once.
/// Registered as a singleton; one processor scope per poll shares it.
/// </summary>
public sealed class OutboxDeferrals(TimeProvider clock)
{
    /// <summary>How long a deferred row is left out of the pending and retry batches.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<GlobalUniqueId, DateTimeOffset> _until = new();

    public void Defer(GlobalUniqueId messageId) => _until[messageId] = clock.GetUtcNow() + Lease;

    public void Release(GlobalUniqueId messageId) => _until.TryRemove(messageId, out _);

    /// <summary>Rows whose lease is still active. Expired leases are dropped on the way.</summary>
    public IReadOnlyList<GlobalUniqueId> Active()
    {
        var now = clock.GetUtcNow();
        var active = new List<GlobalUniqueId>();
        foreach (var (id, until) in _until)
        {
            if (until > now) active.Add(id);
            else _until.TryRemove(new KeyValuePair<GlobalUniqueId, DateTimeOffset>(id, until));
        }
        return active;
    }
}
