using Microsoft.Extensions.Caching.Memory;
using Sddp.Abstractions.ValueObjects;
using Sddp.Api.Middleware;

namespace Sddp.Api.Security;

/// <summary>
/// Process-local cache of "is this user an active member of this project" for
/// <see cref="ProjectMembershipMiddleware"/>, and the revocation record that keeps it honest.
///
/// Removing the cached answer after a member is deactivated or removed is not enough: a request that
/// read the membership just before the commit can store its stale "yes" after the removal and keep
/// the project open for the whole cache lifetime. A revocation therefore records itself, and while
/// that record lives the middleware reads the database instead of the cache. Granting membership only
/// clears both entries, since a stale "no" fails closed. Other API hosts keep their own cache, so
/// <see cref="Duration"/> bounds how long a revoked member can still pass there (it matches the
/// local account-status cache).
/// </summary>
public static class ProjectMembershipCache
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(30);

    public static string Key(GlobalUniqueId userId, GlobalUniqueId projectId) =>
        $"project-membership:{userId}:{projectId}";

    public static string RevokedKey(GlobalUniqueId userId, GlobalUniqueId projectId) =>
        $"project-membership-revoked:{userId}:{projectId}";

    /// <summary>After a member is deactivated or removed and the change has committed.</summary>
    public static void Revoke(IMemoryCache cache, GlobalUniqueId userId, GlobalUniqueId projectId)
    {
        ArgumentNullException.ThrowIfNull(cache);
        cache.Set(RevokedKey(userId, projectId), true, Duration);
        cache.Remove(Key(userId, projectId));
    }

    /// <summary>After a member is added or reactivated and the change has committed.</summary>
    public static void Grant(IMemoryCache cache, GlobalUniqueId userId, GlobalUniqueId projectId)
    {
        ArgumentNullException.ThrowIfNull(cache);
        cache.Remove(RevokedKey(userId, projectId));
        cache.Remove(Key(userId, projectId));
    }

    public static bool IsRevoked(IMemoryCache cache, GlobalUniqueId userId, GlobalUniqueId projectId) =>
        cache.TryGetValue(RevokedKey(userId, projectId), out _);
}
