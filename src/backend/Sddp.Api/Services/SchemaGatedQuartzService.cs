using Microsoft.Extensions.Diagnostics.HealthChecks;
using Quartz;
using Sddp.Api.HealthChecks;

namespace Sddp.Api.Services;

/// <summary>
/// Keeps Quartz initialization behind the upgrade gate so the API can report readiness
/// while the scheduler tables are still being migrated.
/// </summary>
internal sealed class SchemaGatedQuartzService(
    SchemaVersionHealthCheck schema,
    DatabaseReadinessHealthCheck database,
    QuartzHostedService quartz) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var context = new HealthCheckContext();
        while (!stoppingToken.IsCancellationRequested)
        {
            var schemaStatus = await schema.CheckHealthAsync(context, stoppingToken);
            if (schemaStatus.Status == HealthStatus.Healthy)
            {
                var databaseStatus = await database.CheckHealthAsync(context, stoppingToken);
                if (databaseStatus.Status == HealthStatus.Healthy)
                {
                    await quartz.StartAsync(stoppingToken);
                    return;
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await quartz.StopAsync(cancellationToken);
    }
}
