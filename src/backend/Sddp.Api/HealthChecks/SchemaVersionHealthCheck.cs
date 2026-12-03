using System.Globalization;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Sddp.Api.HealthChecks;

/// <summary>
/// Reports the current DB schema migration version from the schema_migrations table.
/// </summary>
public sealed class SchemaVersionHealthCheck(IConfiguration configuration) : IHealthCheck
{
    internal const string RequiredVersionKey = "Database:RequiredSchemaVersion";

    private readonly string? _connectionString = configuration.GetConnectionString("DefaultConnection");
    private readonly int _requiredVersion = ReadRequiredVersion(configuration);

    internal static int ReadRequiredVersion(IConfiguration configuration)
    {
        var value = configuration[RequiredVersionKey];
        if (value is null)
            return 0;
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : -1;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (_requiredVersion < 0)
            return HealthCheckResult.Unhealthy("Database:RequiredSchemaVersion must be a non-negative integer.");

        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            return Unavailable("DefaultConnection is not configured.", "unconfigured");
        }

        try
        {
            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var tableCheckCmd = new NpgsqlCommand(
                "SELECT to_regclass('public.schema_migrations') IS NOT NULL;", connection);
            var tableExists = (bool)(await tableCheckCmd.ExecuteScalarAsync(cancellationToken) ?? false);

            if (!tableExists)
            {
                if (_requiredVersion > 0)
                    return MissingVersion(0);

                return HealthCheckResult.Healthy(
                    "Pre-migration baseline (schema_migrations table not found).",
                    new Dictionary<string, object> { ["schemaVersion"] = 0, ["status"] = "baseline" });
            }

            // A higher version alone does not prove the exact required migration was applied.
            const string versionSql = """
                SELECT version, description, applied_at,
                       EXISTS (SELECT 1 FROM public.schema_migrations WHERE version = $1)
                FROM public.schema_migrations
                ORDER BY version DESC
                LIMIT 1;
                """;

            await using var versionCmd = new NpgsqlCommand(versionSql, connection);
            versionCmd.Parameters.AddWithValue(_requiredVersion);
            await using var reader = await versionCmd.ExecuteReaderAsync(cancellationToken);

            if (await reader.ReadAsync(cancellationToken))
            {
                var version = reader.GetInt32(0);
                if (_requiredVersion > 0 && !reader.GetBoolean(3))
                    return MissingVersion(version);

                var description = reader.GetString(1);
                var appliedAt = reader.GetDateTime(2);

                return HealthCheckResult.Healthy(
                    $"Schema V{version:D3} ({description})",
                    new Dictionary<string, object>
                    {
                        ["schemaVersion"] = version,
                        ["lastMigration"] = $"V{version:D3}__{description}",
                        ["appliedAt"] = appliedAt.ToString("o"),
                        ["status"] = "current"
                    });
            }

            if (_requiredVersion > 0)
                return MissingVersion(0);

            return HealthCheckResult.Healthy(
                "No migrations applied yet.",
                new Dictionary<string, object> { ["schemaVersion"] = 0, ["status"] = "empty" });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Unavailable("Failed to check schema version.", "error", ex);
        }
    }

    private HealthCheckResult MissingVersion(int currentVersion) =>
        HealthCheckResult.Unhealthy($"Waiting for schema migration V{_requiredVersion:D3}.",
            data: new Dictionary<string, object>
            {
                ["schemaVersion"] = currentVersion,
                ["requiredSchemaVersion"] = _requiredVersion,
                ["status"] = "pending"
            });

    private HealthCheckResult Unavailable(string description, string status, Exception? exception = null)
    {
        var data = new Dictionary<string, object>
        {
            ["schemaVersion"] = status == "unconfigured" ? 0 : -1,
            ["status"] = status
        };
        if (_requiredVersion == 0)
            return HealthCheckResult.Degraded(description, exception, data);

        data["requiredSchemaVersion"] = _requiredVersion;
        return HealthCheckResult.Unhealthy(description, exception, data);
    }
}
