using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Sddp.Api.HealthChecks;

/// <summary>
/// Verifies database connectivity and minimal provisioning readiness.
/// </summary>
public sealed class DatabaseReadinessHealthCheck(IConfiguration configuration) : IHealthCheck
{
    private readonly string? _connectionString = configuration.GetConnectionString("DefaultConnection");

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            return HealthCheckResult.Unhealthy("DefaultConnection is not configured.");
        }

        try
        {
            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            const string requiredTablesSql = """
                SELECT COUNT(*)
                FROM information_schema.tables
                WHERE table_schema = 'public'
                  AND table_name IN ('group_codes', 'codes', 'users', 'projects');
                """;

            await using var requiredTablesCommand = new NpgsqlCommand(requiredTablesSql, connection);
            var requiredTableCount = (long)(await requiredTablesCommand.ExecuteScalarAsync(cancellationToken) ?? 0L);
            if (requiredTableCount < 4)
            {
                return HealthCheckResult.Unhealthy("Database schema is not fully provisioned.");
            }

            await using var baseDataCommand = new NpgsqlCommand("SELECT COUNT(*) FROM group_codes;", connection);
            var groupCodeCount = (long)(await baseDataCommand.ExecuteScalarAsync(cancellationToken) ?? 0L);
            if (groupCodeCount == 0)
            {
                return HealthCheckResult.Unhealthy("Database base data is missing.");
            }

            // Specs map these nullable columns; a database upgraded without V030/V032 fails every Spec read.
            const string specColumnsSql = """
                SELECT string_agg(required.migration, ' and ' ORDER BY required.migration)
                FROM (VALUES ('acceptance_conditions', 'V030'), ('last_review_rejection', 'V032')) AS required(name, migration)
                WHERE NOT EXISTS (
                    SELECT 1 FROM information_schema.columns c
                    WHERE c.table_schema = 'public' AND c.table_name = 'specs' AND c.column_name = required.name);
                """;

            await using (var specColumnsCommand = new NpgsqlCommand(specColumnsSql, connection))
            {
                if (await specColumnsCommand.ExecuteScalarAsync(cancellationToken) is string missing)
                    return HealthCheckResult.Unhealthy($"Specification review columns are missing. Apply migration {missing}.");
            }

            const string storageReadinessSql = """
                SELECT name, to_regclass(name) IS NOT NULL AS present,
                       bool_and(coalesce(has_table_privilege(to_regclass(name), privilege), false)) AS usable
                FROM (SELECT * FROM (VALUES
                    (1, 'public.statistics_consents', ARRAY['SELECT','INSERT','UPDATE','DELETE']),
                    (2, 'public.project_search_file_heads', ARRAY['SELECT','INSERT','UPDATE']),
                    (3, 'public.project_search_files', ARRAY['SELECT','INSERT','UPDATE','DELETE'])
                    ) AS existing(priority, name, privileges)
                    UNION ALL
                    SELECT 4, 'public.qrtz_' || suffix, ARRAY['SELECT','INSERT','UPDATE','DELETE']
                    FROM unnest(ARRAY['job_details','triggers','simple_triggers','simprop_triggers','cron_triggers',
                        'blob_triggers','calendars','paused_trigger_grps','fired_triggers','scheduler_state','locks']) AS suffix
                ) AS storage
                CROSS JOIN LATERAL unnest(privileges) AS required(privilege)
                GROUP BY priority, name ORDER BY priority;
                """;

            await using var storageCommand = new NpgsqlCommand(storageReadinessSql, connection);
            await using var storage = await storageCommand.ExecuteReaderAsync(cancellationToken);
            while (await storage.ReadAsync(cancellationToken))
            {
                var name = storage.GetString(0);
                if (name.StartsWith("public.qrtz_", StringComparison.Ordinal) && (!storage.GetBoolean(1) || !storage.GetBoolean(2)))
                    return HealthCheckResult.Unhealthy("Scheduler storage is missing or inaccessible. Check migration V034 and runtime grants.");
                var consent = name == "public.statistics_consents";
                if (!storage.GetBoolean(1))
                    return HealthCheckResult.Unhealthy(consent
                        ? "Weekly statistics consent table is missing. Apply migration V025."
                        : "Project search storage is missing. Apply migration V027.");
                if (!storage.GetBoolean(2))
                    return HealthCheckResult.Unhealthy(consent
                        ? "The API database role lacks required privileges on the weekly statistics consent table."
                        : "The API database role lacks required privileges on project search storage.");
            }

            return HealthCheckResult.Healthy("Database schema and base data are ready.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Failed to validate database readiness.", ex);
        }
    }
}
