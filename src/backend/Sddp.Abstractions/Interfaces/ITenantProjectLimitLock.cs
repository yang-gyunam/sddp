using Sddp.Abstractions.ValueObjects;

namespace Sddp.Abstractions.Interfaces;

/// <summary>
/// Serializes project creation inside one tenant so the project limit holds under concurrent requests.
/// </summary>
public interface ITenantProjectLimitLock
{
    /// <summary>Holds the tenant's creation lock until the current command transaction ends.</summary>
    Task AcquireAsync(GlobalUniqueId tenantId, CancellationToken cancellationToken);
}
