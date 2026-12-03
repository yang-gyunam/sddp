using Npgsql;
using StackExchange.Redis;

namespace Sddp.Api.Configuration;

internal static class HighAvailabilityConfiguration
{
    internal const string Key = "HighAvailability:Enabled";

    internal static ServerConfigurationPreflight.Issue? Validate(
        IConfiguration configuration, DistributionInfo distribution, out bool enabled)
    {
        enabled = false;
        if (configuration[Key] is { } value && !bool.TryParse(value, out enabled))
            return new(Key, "invalid-boolean");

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
