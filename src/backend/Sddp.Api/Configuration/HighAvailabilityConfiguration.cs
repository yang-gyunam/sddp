using System.Globalization;
using Npgsql;
using StackExchange.Redis;

namespace Sddp.Api.Configuration;

internal static class HighAvailabilityConfiguration
{
    internal const string Key = "HighAvailability:Enabled";
    internal const string MinWorkerThreadsKey = "HighAvailability:MinWorkerThreads";
    internal const int MaxMinWorkerThreads = 1000;

    /// <summary>
    /// The worker-thread floor set for high availability: null when unset, 0 to keep the runtime's minimum.
    /// It takes effect only in high-availability mode, where the startup raises the thread pool minimum to it.
    /// </summary>
    internal static int? ReadMinWorkerThreads(IConfiguration configuration) =>
        TryReadMinWorkerThreads(configuration[MinWorkerThreadsKey], out var threads) ? threads : null;

    private static bool TryReadMinWorkerThreads(string? value, out int threads)
    {
        threads = 0;
        // Digits only: no sign, whitespace or separators.
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out threads)
            && threads <= MaxMinWorkerThreads;
    }

    internal static ServerConfigurationPreflight.Issue? Validate(
        IConfiguration configuration, DistributionInfo distribution, out bool enabled)
    {
        enabled = false;
        if (configuration[Key] is { } value && !bool.TryParse(value, out enabled))
            return new(Key, "invalid-boolean");

        if (configuration[MinWorkerThreadsKey] is { } floor)
        {
            if (!TryReadMinWorkerThreads(floor, out _))
                return new(MinWorkerThreadsKey, "invalid-integer");
            // Without high availability nothing applies the floor, so a set value would mislead.
            if (!enabled)
                return new(MinWorkerThreadsKey, "requires-high-availability");
        }

        if (enabled)
            return distribution.Edition == "ai" ? null : new(Key, "requires-pro-edition");

        const string databaseKey = "ConnectionStrings:DefaultConnection";
        try
        {
            var database = new NpgsqlConnectionStringBuilder(configuration[databaseKey]);
            if (database.Host?.Contains(',') == true)
                return new(databaseKey, "requires-high-availability");
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException or NotSupportedException)
        {
            return new(databaseKey, "invalid-connection");
        }

        const string redisKey = "Redis:ConnectionString";
        try
        {
            var redis = ConfigurationOptions.Parse(configuration[redisKey] ?? "localhost:6379");
            if (redis.EndPoints.Count > 1 || !string.IsNullOrWhiteSpace(redis.ServiceName))
                return new(redisKey, "requires-high-availability");
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException or NotSupportedException)
        {
            return new(redisKey, "invalid-connection");
        }

        return null;
    }
}
