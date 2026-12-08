using Microsoft.AspNetCore.SignalR;
using System.Reflection;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scalar.AspNetCore;
using Serilog;
using Sddp.Abstractions.Constants;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Interfaces;
using Sddp.Api.Configuration;
using Sddp.Api.Extensions;
using Sddp.Api.HealthChecks;
using Sddp.Api.Hubs;
using Sddp.Api.Middleware;
using Sddp.Api.Serialization;
using Sddp.Api.Security;
using Sddp.Api.Services;
using Sddp.Application.Behaviors;
using Sddp.Application.Requests;
using Sddp.Application.Services;
using Sddp.Infrastructure.Persistence.Contexts;
using Sddp.Infrastructure.Persistence.Seeding;
using Sddp.Infrastructure.Services;
using Quartz;

// Configure the Serilog bootstrap logger
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

var serverConfigOptions = args.Where(ServerConfigurationPreflight.IsOption).ToArray();
var checkingServerConfig = serverConfigOptions.Length != 0;
var preparingInitialAdmin = args.FirstOrDefault() == InitialAdminPassword.Command;
try
{
    Func<WebApplicationBuilder, Task<int>>? editionCommand = null;
    ConfigureEditionStartupCommand(args, ref editionCommand);
    var builder = WebApplication.CreateBuilder(preparingInitialAdmin || editionCommand is not null ? [] : checkingServerConfig
        ? args.Where(argument => !ServerConfigurationPreflight.IsOption(argument)).ToArray()
        : args);
    // Before DistributionInfo reads the feature flags: an edition may add its own settings file.
    ConfigureEditionConfiguration(builder);
    // After every settings source: PostgreSQL connections skip the blocking GSSAPI probe unless configured.
    DatabaseConnectionDefaults.Apply(builder.Configuration);
    if (preparingInitialAdmin)
    {
        Environment.ExitCode = await InitialAdminPassword.PrepareAsync(args.AsMemory(1), builder);
        return;
    }
    if (editionCommand is not null)
    {
        Environment.ExitCode = await editionCommand(builder);
        return;
    }

    var distribution = Sddp.Api.Configuration.DistributionInfo.Load(builder.Configuration);
    var availabilityIssue = HighAvailabilityConfiguration.Validate(builder.Configuration, distribution, out var highAvailability);

    if (checkingServerConfig)
    {
        var report = ServerConfigurationPreflight.Evaluate(builder, distribution, serverConfigOptions, highAvailability, availabilityIssue);
        if (serverConfigOptions.Contains(ServerConfigurationPreflight.CheckOption) || !report.Valid)
        {
            report.Write();
            return;
        }
        checkingServerConfig = false;
        Log.Information("Server configuration fingerprint {ConfigurationFingerprint} verified", report.Fingerprint);
    }

    if (availabilityIssue is not null)
    {
        ServerConfigurationPreflight.Failure(availabilityIssue.Key, availabilityIssue.Code).Write();
        return;
    }

    if (SchemaVersionHealthCheck.ReadRequiredVersion(builder.Configuration) < 0)
    {
        Log.Error("{ConfigurationKey} must be a non-negative integer", SchemaVersionHealthCheck.RequiredVersionKey);
        Environment.ExitCode = 2;
        return;
    }

    builder.Services.AddSingleton(new SchemaVersionHealthCheck(builder.Configuration));

    Log.Information("Starting SDDP API...");

    // Configure Serilog. Skip in the Testing environment to avoid global logger conflicts.
    if (!builder.Environment.IsEnvironment("Testing"))
    {
        builder.Host.UseSerilog((context, _, configuration) => DiagnosticLogSink.Configure(context, configuration));
    }

    // OpenTelemetry traces and metrics. Skip in the Testing environment.
    if (!builder.Environment.IsEnvironment("Testing"))
    {
        builder.Services.AddOpenTelemetryObservability(builder.Configuration);
    }

    // ===== Service Registration =====

    // HttpContext access for capturing audit log IP/UserAgent details
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<IRequestContextProvider, HttpRequestContextProvider>();

    // Infrastructure (DbContext, Repositories, UnitOfWork, Outbox)
    builder.Services.AddInfrastructure(builder.Configuration);

    ProductionSecretGuard.EnsureSafe(builder.Environment, builder.Configuration);

    builder.Services.AddSddpAuthentication(builder.Configuration, builder.Environment);
    builder.Services.AddSensitiveReadMonitoring(builder.Environment);

    // Authorization policies (role- and permission-based)
    builder.Services.AddAuthorizationPolicies();
    builder.Services.AddDiagramServices();
    builder.Services.AddHttpClient(WeeklyStatistics.Client, client => client.Timeout = TimeSpan.FromSeconds(5))
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    builder.Services.AddSingleton<WeeklyStatistics>();
    builder.Services.AddHostedService<WeeklyStatisticsWorker>();

    // CORS
    builder.Services.AddCorsPolicy(builder.Configuration);

    // Swagger/OpenAPI
    builder.Services.AddSwaggerDocumentation();

    // Shared Redis infrastructure. Test hosts supply their own stores.
    if (!builder.Environment.IsEnvironment("Testing"))
    {
        builder.Services.AddRedisInfrastructure(builder.Configuration);
    }

    // Tenant context (multi-tenant)
    builder.Services.AddScoped<ITenantContext, TenantContext>();
    builder.Services.AddSingleton<IRecoveryJobQueue, RecoveryJobQueue>();

    // Version Diff Service
    builder.Services.AddScoped<IVersionDiffService, VersionDiffService>();

    // Spec doc service (generation and rendering)

    // Audit Log Service (Timeline)
    builder.Services.AddScoped<IAuditLogService, AuditLogService>();

    // User/Role/Permission Services


    // MediatR (CQRS - for command/query handlers generated by the generator)
    builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(ICommand<>).Assembly));
    // Settings fallbacks and generation guidance; an edition registers its own (Pro/Program.Pro.cs).
    builder.Services.TryAddSingleton(SystemConfigDefaults.Shared);
    builder.Services.TryAddSingleton(GenerationGuidance.Shared);
    builder.Services.AddValidatorsFromAssembly(typeof(ICommand<>).Assembly);
    builder.Services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
    // Ahead of TransactionBehavior on purpose: its work runs after the commit. Constrained
    // to IProducesArtifactDescriptor, so DI skips it for every other request.
    builder.Services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ArtifactDescriptorBehavior<,>));
    builder.Services.AddScoped(typeof(IPipelineBehavior<,>), typeof(TransactionBehavior<,>));
    // After TransactionBehavior: an edition's behaviors record their outbox rows inside the transaction.
    ConfigureEditionPipeline(builder.Services);
    builder.Services.AddScoped(typeof(IPipelineBehavior<,>), typeof(RepositoryConfirmationBehavior<,>));
    builder.Services.AddScoped(typeof(IPipelineBehavior<,>), typeof(AuditBehavior<,>));

    // SignalR
    var signalR = builder.Services.AddSignalR(options =>
        {
            options.AddFilter<ActiveUserHubFilter>();
        })
        .AddJsonProtocol(options =>
        {
            options.PayloadSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        });
    builder.Services.AddSingleton<RedisPresenceTracker>();
    builder.Services.AddSingleton<IPresenceTracker>(sp => sp.GetRequiredService<RedisPresenceTracker>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<RedisPresenceTracker>());
    builder.Services.AddScoped<IConversationHubService, ConversationHubService>();
    builder.Services.AddScoped<ISpecNotificationService, SpecNotificationService>();
    builder.Services.AddScoped<ITimelineNotificationService, TimelineNotificationService>();
    builder.Services.AddScoped<INotificationService, NotificationService>();

    // The Testing factory replaces the production scheduler.
    if (!builder.Environment.IsEnvironment("Testing"))
    {
        Action<SchedulerBuilder.PersistentStoreOptions>? configureCluster = null;
        if (highAvailability)
            ConfigureEditionHighAvailability(builder, signalR, ref configureCluster);
        builder.Services.AddQuartzServices(builder.Configuration, configureCluster);
    }

    // AI services (Ollama client)
    Action<IServiceCollection, IConfiguration>? aiModule = null;
    ConfigureEditionServices(builder, distribution, ref aiModule);
    builder.Services.AddSddpAiModule(builder.Configuration, distribution, aiModule);

    // Speech-to-text services (Whisper client)
    builder.Services.AddSpeechServices(builder.Configuration);

    // Memory cache for process-local lookups such as active account checks.
    builder.Services.AddMemoryCache();

    ConfigureEditionDiagnostics(builder);

    // Health checks. Exclude external dependency checks in the Testing environment.
    builder.Services.AddServiceStatus(builder.Configuration);
    ConfigureEditionHealth(builder, distribution);
    var healthChecks = builder.Services.AddHealthChecks();
    if (!builder.Environment.IsEnvironment("Testing"))
    {
        healthChecks
            .AddCheck<DatabaseReadinessHealthCheck>("database_readiness")
            .AddCheck<RedisConnectivityHealthCheck>("redis_connectivity")
            .AddCheck<SchemaVersionHealthCheck>("schema_version");
    }

    // Controllers + JSON options
    builder.Services.AddControllers()
        .AddJsonOptions(options =>
        {
            options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase; // camelCase for frontend compatibility
            options.JsonSerializerOptions.PropertyNameCaseInsensitive = true; // Ignore case
            options.JsonSerializerOptions.Converters.Add(new TermCategoryJsonConverter());
            options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()); // Serialize enums as strings
        });

    var app = builder.Build();
    _ = app.Services.GetService<PrivacyMetrics>();

    // ===== Development Environment Auto Migration and Seeding =====
    if (app.Environment.IsDevelopment())
    {
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;

        try
        {
            var context = services.GetRequiredService<SddpDbContext>();

            // Seed initial data
            var seeder = new DatabaseSeeder(
                context,
                services.GetRequiredService<ILogger<DatabaseSeeder>>(),
                services.GetRequiredService<SystemRoleCatalog>(),
                services.GetServices<IDatabaseSeedContributor>());
            await seeder.SeedAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "An error occurred during database migration/seeding");
            // Continue even if migration fails in development; migrations may not exist yet.
        }
    }

    // Refuse to serve known development credentials outside the explicit loopback-only profile.
    await DevelopmentCredentialGuard.EnsureSafeAsync(app);

    // ===== Middleware Pipeline =====

    // Request logging (first)
    app.UseRequestLogging();

    // Exception handling
    app.UseExceptionHandling();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        // Scalar API Reference UI: http://localhost:5001/scalar/v1
        app.MapScalarApiReference();
    }

    // Shared with the public host. Keep security-sensitive ordering in one implementation so a
    // full-file publish overlay cannot silently omit resource-scope authorization again.
    app.UseSddpSecurityPipeline();
    app.UseSddpAi();

    // ===== Endpoint Mapping =====

    // Health Check (JSON response with schema version, DB readiness, Redis)
    app.MapHealthChecks("/health", new HealthCheckOptions
    {
        ResponseWriter = async (context, report) =>
        {
            context.Response.ContentType = "application/json";
            var result = new
            {
                status = report.Status.ToString(),
                totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 1),
                entries = report.Entries.ToDictionary(
                    e => e.Key,
                    e => new
                    {
                        status = e.Value.Status.ToString(),
                        description = e.Value.Description,
                        durationMs = Math.Round(e.Value.Duration.TotalMilliseconds, 1),
                        data = e.Value.Data.Count > 0 ? e.Value.Data : null
                    })
            };
            await context.Response.WriteAsJsonAsync(result);
        }
    });

    // API Controllers
    app.MapControllers();

    // SignalR Hubs
    app.MapHub<ConversationHub>("/hubs/conversation", options => ConfigureEditionHubTransport(app, options))
        .RequireCors("DefaultPolicy");
    app.MapHub<DashboardHub>("/hubs/dashboard", options => ConfigureEditionHubTransport(app, options))
        .RequireCors("DefaultPolicy");

    // API information endpoint (dynamic version: Assembly InformationalVersion)
    var appVersion = Assembly.GetExecutingAssembly()
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
        ?? "0.0.0";
    app.MapGet("/", () => Results.Ok(new
    {
        Name = "SDDP API",
        Version = appVersion,
        Environment = app.Environment.EnvironmentName,
        Timestamp = DateTime.UtcNow
    }))
    .WithName("ApiInfo")
    .WithTags("Info")
    .AllowAnonymous();

    Log.Information("SDDP API started successfully");

    app.Run();
}
catch (Exception) when (checkingServerConfig)
{
    ServerConfigurationPreflight.Failure("configuration", "configuration-load-failed").Write();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
    Environment.ExitCode = 1;
}
finally
{
    Log.CloseAndFlush();
}

// Make Program class accessible to integration tests
public partial class Program
{
    // Edition extension points. The Pro build implements them in
    // Pro/Program.Pro.cs. Without an implementation the compiler drops each call, so the Free edition
    // ships this file unchanged.
    static partial void ConfigureEditionConfiguration(WebApplicationBuilder builder);
    static partial void ConfigureEditionStartupCommand(string[] args, ref Func<WebApplicationBuilder, Task<int>>? command);
    static partial void ConfigureEditionPipeline(IServiceCollection services);
    static partial void ConfigureEditionHighAvailability(WebApplicationBuilder builder, ISignalRServerBuilder signalR,
        ref Action<SchedulerBuilder.PersistentStoreOptions>? configureCluster);
    static partial void ConfigureEditionServices(WebApplicationBuilder builder,
        Sddp.Api.Configuration.DistributionInfo distribution, ref Action<IServiceCollection, IConfiguration>? aiModule);
    static partial void ConfigureEditionDiagnostics(WebApplicationBuilder builder);
    static partial void ConfigureEditionHealth(WebApplicationBuilder builder, Sddp.Api.Configuration.DistributionInfo distribution);
    static partial void ConfigureEditionHubTransport(WebApplication app, Microsoft.AspNetCore.Http.Connections.HttpConnectionDispatcherOptions options);
}
