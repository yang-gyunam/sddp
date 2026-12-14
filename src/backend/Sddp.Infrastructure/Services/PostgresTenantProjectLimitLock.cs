using Microsoft.EntityFrameworkCore;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Infrastructure.Persistence.Contexts;

namespace Sddp.Infrastructure.Services;

/// <summary>
/// Takes a transaction-scoped advisory lock per tenant. There is no tenants table to lock a row of.
/// </summary>
public sealed class PostgresTenantProjectLimitLock(SddpDbContext db) : ITenantProjectLimitLock
{
    public async Task AcquireAsync(GlobalUniqueId tenantId, CancellationToken cancellationToken)
    {
        // In-memory fixtures have no concurrent writers to serialize.
        if (!db.Database.IsNpgsql()) return;
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("The project limit lock must be taken inside the command transaction.");
        var key = $"sddp:project-limit:{tenantId}";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }
}
