namespace Sddp.Abstractions.Interfaces;

/// <summary>Tenant-scoped conversation hub presence across API nodes.</summary>
public interface IPresenceTracker
{
    Task<bool> UserConnectedAsync(string tenant, string userId, string connectionId);
    Task<bool> UserDisconnectedAsync(string tenant, string userId, string connectionId);
    Task<string[]> GetOnlineUsersAsync(string tenant);
    Task<string[]> GetConnectionIdsAsync(string tenant, string userId);
}
