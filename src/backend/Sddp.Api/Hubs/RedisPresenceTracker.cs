using Microsoft.AspNetCore.SignalR;
using Sddp.Abstractions.Interfaces;
using Sddp.Api.Services;
using StackExchange.Redis;

namespace Sddp.Api.Hubs;

public sealed class RedisPresenceTracker(IServiceProvider services, RedisCacheKeyPrefix prefix,
    IHubContext<ConversationHub> hub, ILogger<RedisPresenceTracker> logger) : BackgroundService, IPresenceTracker
{
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Dictionary<string, PresenceTracker> _local = new();
    private IDatabase Store => services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();

    // Both sorted sets use the same Redis clock and cluster hash slot.
    private RedisKey Users(string tenant) => $"{prefix.Value}presence:{{{tenant}}}:users";
    private RedisKey Connections(string tenant, string user) => $"{prefix.Value}presence:{{{tenant}}}:user:{user}";
    private const int LeaseSeconds = 30;
    private const string Clock = "local now = tonumber(redis.call('TIME')[1])\n";
    private const string Change = Clock + """
        redis.call('ZREMRANGEBYSCORE', KEYS[2], '-inf', now)
        local before = redis.call('ZCARD', KEYS[2])
        local changed
        if ARGV[3] == 'remove' then
            changed = redis.call('ZREM', KEYS[2], ARGV[2])
        else
            changed = redis.call('ZADD', KEYS[2], now + tonumber(ARGV[4]), ARGV[2])
        end
        local last = redis.call('ZREVRANGE', KEYS[2], 0, 0, 'WITHSCORES')
        if #last == 0 then
            redis.call('ZREM', KEYS[1], ARGV[1])
            return changed
        end
        redis.call('ZADD', KEYS[1], last[2], ARGV[1])
        redis.call('EXPIRE', KEYS[1], ARGV[4])
        redis.call('EXPIRE', KEYS[2], ARGV[4])
        if before == 0 then return 1 else return 0 end
        """;
    private Task<RedisResult> ChangeAsync(string tenant, string user, string connection, string action) =>
        Store.ScriptEvaluateAsync(Change, [Users(tenant), Connections(tenant, user)], [user, connection, action, LeaseSeconds]);

    public async Task<bool> UserConnectedAsync(string tenant, string userId, string connectionId)
    {
        await _gate.WaitAsync();
        try
        {
            var first = (int)await ChangeAsync(tenant, userId, connectionId, "add") == 1;
            if (!_local.TryGetValue(tenant, out var local)) _local[tenant] = local = new();
            local.UserConnected(userId, connectionId);
            return first;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> UserDisconnectedAsync(string tenant, string userId, string connectionId)
    {
        await _gate.WaitAsync();
        try
        {
            if (_local.TryGetValue(tenant, out var local))
            {
                local.UserDisconnected(userId, connectionId);
                if (local.GetOnlineUsers().Length == 0) _local.Remove(tenant);
            }
            return (int)await ChangeAsync(tenant, userId, connectionId, "remove") == 1;
        }
        finally { _gate.Release(); }
    }

    private async Task<string[]> ReadAsync(RedisKey key)
    {
        const string live = Clock + """
            redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', now)
            return redis.call('ZRANGE', KEYS[1], 0, -1)
            """;
        return (string[])(await Store.ScriptEvaluateAsync(live, [key]))!;
    }

    public Task<string[]> GetOnlineUsersAsync(string tenant) => ReadAsync(Users(tenant));
    public Task<string[]> GetConnectionIdsAsync(string tenant, string userId) => ReadAsync(Connections(tenant, userId));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Presence refresh failed; live connections will retry on the next heartbeat");
            }
        }
    }

    private async Task RefreshAsync(CancellationToken ct)
    {
        Dictionary<string, string[]> recipients = new();
        await _gate.WaitAsync(ct);
        try
        {
            // Submit renewals before releasing the lock so a disconnect cannot be resurrected.
            var renewals = new List<Task>();
            foreach (var (tenant, local) in _local)
            {
                var users = local.GetOnlineUsers();
                recipients[tenant] = users.SelectMany(local.GetConnectionIds).ToArray();
                foreach (var user in users)
                    foreach (var connection in local.GetConnectionIds(user))
                        renewals.Add(ChangeAsync(tenant, user, connection, "add"));
            }
            await Task.WhenAll(renewals);
        }
        finally { _gate.Release(); }
        foreach (var (tenant, connections) in recipients)
        {
            var online = await GetOnlineUsersAsync(tenant);
            await hub.Clients.Clients(connections).SendAsync("PresenceState",
                new { OnlineUserIds = online, Timestamp = DateTimeOffset.UtcNow }, ct);
        }
    }
}
