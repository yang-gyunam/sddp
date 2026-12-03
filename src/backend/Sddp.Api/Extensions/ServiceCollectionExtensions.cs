using Sddp.Api.Hubs;
using Microsoft.AspNetCore.DataProtection;
using System.Data;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Quartz;
using Sddp.Abstractions.Interfaces;
using Sddp.Api.Constants;
using Sddp.Api.HealthChecks;
using Sddp.Api.Services;
using StackExchange.Redis;
using Sddp.Application.Services;
using Sddp.Application.Telemetry;
using Sddp.Abstractions.Interfaces.Snapshots;
using Sddp.Infrastructure.Jobs.Quartz;
using Sddp.Infrastructure.Jobs;
using Sddp.Infrastructure.Persistence;
using Sddp.Infrastructure.Persistence.Interceptors;
using Sddp.Infrastructure.Persistence.Outbox;
using Sddp.Domain.Events;
using Sddp.Infrastructure.Persistence.Projections;
using Sddp.Infrastructure.Persistence.Repositories;
using Sddp.Infrastructure.Services;
using Sddp.Infrastructure.Speech;
using System.Security.Claims;
using Sddp.Abstractions.ValueObjects;
using Sddp.Infrastructure.Persistence.Contexts;

namespace Sddp.Api.Extensions;

/// <summary>
/// Service registration extension methods
/// </summary>
public static partial class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers infrastructure services
    /// </summary>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Interceptors
        services.AddScoped<AuditableEntityInterceptor>();
        services.AddScoped<SoftDeleteInterceptor>();
        services.AddScoped<VersioningInterceptor>();
        services.AddScoped<DomainEventOutboxInterceptor>();

        // DbContext (EF Core - Command Side)
        services.AddDbContext<SddpDbContext>((sp, options) =>
        {
            var connectionString = configuration.GetConnectionString("DefaultConnection");
            options.UseNpgsql(connectionString, npgsqlOptions =>
            {
                npgsqlOptions.MigrationsAssembly(typeof(SddpDbContext).Assembly.FullName);
                npgsqlOptions.EnableRetryOnFailure(3);
            });

            // Add interceptors
            options.AddInterceptors(
                sp.GetRequiredService<AuditableEntityInterceptor>(),
                sp.GetRequiredService<SoftDeleteInterceptor>(),
                sp.GetRequiredService<VersioningInterceptor>(),
                sp.GetRequiredService<DomainEventOutboxInterceptor>());
        });

        // Dapper (Query Side) - IDbConnection
        services.AddScoped<IDbConnection>(sp =>
        {
            var connectionString = configuration.GetConnectionString("DefaultConnection");
            return new NpgsqlConnection(connectionString);
        });

        // Unit of Work
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // Repositories
        services.AddScoped(typeof(IRepository<>), typeof(RepositoryBase<>));
        services.AddScoped(typeof(IReadRepository<>), typeof(DapperRepository<>));

        // Git Artifact Repository
        services.Configure<GitRepositoryOptions>(configuration.GetSection("Git"));
        services.AddSingleton(sp => new GitEditionPolicy(
            sp.GetRequiredService<Sddp.Api.Configuration.DistributionInfo>().Edition != "free"));
        services.AddDataProtection().SetApplicationName("SDDP")
            .PersistKeysToFileSystem(new DirectoryInfo(configuration["Git:CredentialKeyPath"] ?? "data/git-credential-keys"));
        services.AddSingleton<IGitCredentialProtector, Sddp.Api.Configuration.GitCredentialProtector>();
        services.AddScoped<IGitConnectionService, GitConnectionService>();
        services.AddScoped<IGitRepositoryAccess, GitRepositoryAccess>();
        services.AddHttpClient<IGitRemoteInspector, GitRemoteInspector>(client => client.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<IProjectStorageLock, PostgresProjectStorageLock>();
        services.AddScoped<IArtifactRepositoryService, GitArtifactRepositoryService>();
        services.AddScoped<IRepositoryConnectionChecker, GitRepositoryConnectionChecker>();
        services.AddScoped<GitProjectFileRepository>();
        services.AddScoped<IProjectFileRepository>(sp => sp.GetRequiredService<GitProjectFileRepository>());
        services.AddScoped<IProjectSearchFileIndex, GitProjectSearchIndex>();
        services.AddScoped<IProjectSearchSession, Sddp.Infrastructure.Persistence.ProjectSearchSession>();

        // Artifact descriptors (SDDP-owned storage, separate from the customer checkout)
        services.Configure<ArtifactDescriptorOptions>(configuration.GetSection("ArtifactDescriptor"));
        services.AddSingleton<IArtifactDescriptorSerializer, YamlArtifactDescriptorSerializer>();
        services.AddScoped<IArtifactDescriptorStore, FileArtifactDescriptorStore>();

        // Outbox
        services.AddScoped<OutboxDeliveryContext>();
        services.AddScoped<IOutboxProcessor, OutboxProcessor>();
        // One lease registry per process: each poll's processor scope must see the rows earlier polls deferred.
        services.AddSingleton(sp => new OutboxDeferrals(sp.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddScoped<ProjectionOutboxMessageHandler>();
        services.AddScoped<TimelineOutboxMessageHandler>();
        services.AddScoped<ConversationOutboxMessageHandler>();
        services.AddScoped<NotificationOutboxMessageHandler>();
        services.AddScoped<IOutboxMessageHandler>(sp => new CompositeOutboxMessageHandler(
        [
            sp.GetRequiredService<ProjectionOutboxMessageHandler>(),
            sp.GetRequiredService<TimelineOutboxMessageHandler>(),
            sp.GetRequiredService<ConversationOutboxMessageHandler>(),
            sp.GetRequiredService<NotificationOutboxMessageHandler>(),
        ]));
        services.AddScoped<IOutboxEnqueuer, OutboxEnqueuer>();
        services.AddHostedService<OutboxBackgroundService>();

        // Snapshots
        services.AddScoped<IProjectSnapshotService, ProjectSnapshotService>();
        services.AddScoped<IConversationMessageStats, ConversationMessageStats>();

        // Projections
        services.AddScoped<IProjectionDispatcher, ProjectionDispatcher>();
        services.AddScoped<IProjectionHandler<SpecStatusChangedEvent>, SpecStatusChangedProjectionHandler>();

        return services;
    }

    /// <summary>
    /// Registers JWT authentication services
    /// </summary>
    public static IServiceCollection AddJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var jwtSection = configuration.GetSection("Jwt");
        var secret = jwtSection["Secret"] ?? throw new InvalidOperationException("JWT Secret is not configured");
        var issuer = jwtSection["Issuer"] ?? "sddp-api";
        var audience = jwtSection["Audience"] ?? "sddp-client";

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                // Require issuer validation
                ValidateIssuer = true,
                ValidIssuer = issuer,

                // Require audience validation
                ValidateAudience = true,
                ValidAudience = audience,

                // Require lifetime validation
                ValidateLifetime = true,

                // Require signing-key validation
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),

                // Remove clock skew for stricter validation
                ClockSkew = TimeSpan.Zero
            };

            options.Events = new JwtBearerEvents
            {
                // SignalR: extract the token from an HttpOnly cookie on hub routes
                OnMessageReceived = context =>
                {
                    var path = context.HttpContext.Request.Path;
                    if (path.StartsWithSegments("/hubs"))
                    {
                        var accessToken = context.Request.Cookies[AuthCookieNames.HubAccessToken];
                        if (!string.IsNullOrWhiteSpace(accessToken))
                        {
                            context.Token = accessToken;
                        }
                    }

                    return Task.CompletedTask;
                },
                OnAuthenticationFailed = context =>
                {
                    if (context.Exception is SecurityTokenExpiredException)
                    {
                        context.Response.Headers.Append("X-Token-Expired", "true");
                    }
                    return Task.CompletedTask;
                },

                OnTokenValidated = async context =>
                {
                    // Same order the rest of the pipeline reads it in (BaseApiController,
                    // TenantContextMiddleware) so this cannot disagree about who the caller is.
                    var subject = context.Principal?.FindFirst("sub")?.Value
                        ?? context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

                    if (!GlobalUniqueId.TryParse(subject, out var userId))
                    {
                        // A token carrying no usable subject cannot be checked, so it is not trusted.
                        context.Fail("Token has no usable subject claim.");
                        return;
                    }

                    var gate = context.HttpContext.RequestServices
                        .GetRequiredService<IActiveUserGate>();

                    if (!await gate.IsActiveAsync(userId, context.HttpContext.RequestAborted))
                    {
                        context.Fail("The account behind this token is no longer active.");
                    }
                }
            };
        });

        // Authorization policies are registered in AddAuthorizationPolicies()
        // services.AddAuthorization(); -- removed and replaced by AddAuthorizationPolicies()

        return services;
    }

    /// <summary>
    /// Registers the CORS policy
    /// </summary>
    public static IServiceCollection AddCorsPolicy(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var allowedOrigins = ResolveAllowedOrigins(configuration);

        services.AddCors(options =>
        {
            // Allowed header/method whitelist (avoids the insecure AllowAny* anti-pattern)
            var allowedHeaders = new[]
            {
                "Content-Type",
                "Authorization",
                "X-Correlation-Id",
                "X-Tenant-Id",
                "X-Project-Id",
                AuthCookieNames.CsrfHeader,
                // Knowledge mutations carry the expected revision for optimistic concurrency.
                // Omitting it here passes preflight but makes the browser drop the PUT itself.
                "If-Match",
                // SignalR negotiate preflight uses these non-simple headers
                "X-Requested-With",
                "X-SignalR-User-Agent"
            };
            var allowedMethods = new[] { "GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS" };

            options.AddPolicy("DefaultPolicy", builder =>
            {
                builder.WithOrigins(allowedOrigins)
                       .WithHeaders(allowedHeaders)
                       .WithMethods(allowedMethods)
                       .AllowCredentials();
            });
        });

        return services;
    }

    internal static string[] ResolveAllowedOrigins(IConfiguration configuration)
    {
        var configuredOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        var defaultOrigins = new[] { "http://localhost:3500", "http://localhost:5173", "http://localhost:9010" };
        var baseOrigins = configuredOrigins.Length > 0 ? configuredOrigins : defaultOrigins;
        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var origin in baseOrigins)
        {
            if (string.IsNullOrWhiteSpace(origin))
            {
                continue;
            }

            var normalized = origin.Trim().TrimEnd('/');
            resolved.Add(normalized);

            if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
            {
                continue;
            }

            if (!IsLoopbackHost(uri.Host))
            {
                continue;
            }

            var port = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
            resolved.Add($"{uri.Scheme}://localhost{port}");
            resolved.Add($"{uri.Scheme}://127.0.0.1{port}");
            resolved.Add($"{uri.Scheme}://[::1]{port}");
        }

        return resolved.ToArray();
    }

    private static bool IsLoopbackHost(string host)
    {
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Registers Swagger/OpenAPI services
    /// JWT authentication must be configured separately in the Swagger UI client
    /// (for example, via SwaggerUIOptions.ConfigObject.AdditionalItems)
    /// </summary>
    public static IServiceCollection AddSwaggerDocumentation(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddOpenApi(options =>
        {
            // Add API metadata
            options.AddDocumentTransformer((document, context, cancellationToken) =>
            {
                document.Info.Title = "SDDP API";
                document.Info.Version = "v1";
                document.Info.Description = "Spec-Driven Design Platform API\n\n" +
                    "**Authentication**: Include a Bearer token in the Authorization header.\n" +
                    "Example: `Authorization: Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...`";

                return Task.CompletedTask;
            });
        });

        return services;
    }

    /// <summary>
    /// Registers the refresh-token store (Redis-first)
    /// </summary>
    public static IServiceCollection AddTokenStorage(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var redisSection = configuration.GetSection("Redis");
        var connectionString = redisSection["ConnectionString"] ?? "localhost:6379";
        var instanceName = redisSection["InstanceName"] ?? "sddp:";

        services.AddStackExchangeRedisCache(options =>
        {
            options.Configuration = connectionString;
            options.InstanceName = instanceName;
        });

        // Refresh token rotation needs an atomic take, which IDistributedCache cannot express,
        // so the store also reaches Redis directly. One multiplexer is shared per process, as
        // StackExchange.Redis intends.
        services.AddSingleton<IConnectionMultiplexer>(
            _ => ConnectionMultiplexer.Connect(connectionString));
        services.AddSingleton(new RedisCacheKeyPrefix(instanceName));

        services.AddScoped<IRefreshTokenStore, RedisRefreshTokenStore>();


        return services;
    }

    /// <summary>
    /// Registers Quartz.NET background jobs persisted in PostgreSQL.
    /// </summary>
    internal static IServiceCollection AddQuartzServices(this IServiceCollection services, IConfiguration configuration,
        Action<SchedulerBuilder.PersistentStoreOptions>? configureCluster)
    {
        // SLA monitoring remains available independently of AI module registration.
        services.AddScoped<ApprovalSlaMonitorJob>();
        services.Configure<QuartzOptions>(options =>
        {
            options.Scheduling.IgnoreDuplicates = true;
            options.Scheduling.OverWriteExistingData = false;
        });
        services.AddQuartz(q =>
        {
            q.UseSimpleTypeLoader();
            q.SchedulerName = "SDDP";
            q.SchedulerId = configureCluster is null ? "NON_CLUSTERED" : "AUTO";
            q.UsePersistentStore(store =>
            {
                store.UseProperties = true;
                store.UsePostgres(configuration.GetConnectionString("DefaultConnection")
                    ?? throw new InvalidOperationException("DefaultConnection is required for scheduling."));
                store.UseSystemTextJsonSerializer();
                configureCluster?.Invoke(store);
            });

            q.UseDefaultThreadPool(tp =>
            {
                tp.MaxConcurrency = 2; // Limit concurrent AI jobs (previous WorkerCount=2)
            });

            // Recurring: Approval SLA monitor (every 15 minutes)
            var slaJobKey = new JobKey("approval-sla-monitor");
            q.AddJob<ApprovalSlaMonitorQuartzJob>(opts => opts.WithIdentity(slaJobKey).RequestRecovery().StoreDurably());
            q.AddTrigger(opts => opts
                .ForJob(slaJobKey)
                .WithIdentity("approval-sla-monitor-trigger")
                .WithCronSchedule("0 */15 * * * ?"));

            // Register RetryJobListener
            q.AddJobListener<RetryJobListener>();
        });

        if (SchemaVersionHealthCheck.ReadRequiredVersion(configuration) > 0)
        {
            services.Configure<QuartzHostedServiceOptions>(options => options.WaitForJobsToComplete = true);
            services.AddSingleton<QuartzHostedService>();
            services.AddSingleton<DatabaseReadinessHealthCheck>();
            services.AddHostedService<SchemaGatedQuartzService>();
        }
        else
        {
            services.AddQuartzHostedService(options => options.WaitForJobsToComplete = true);
        }

        // IJobScheduler abstraction
        services.AddSingleton<IJobScheduler, QuartzJobScheduler>();

        return services;
    }

    /// <summary>
    /// Registers speech-to-text services (Whisper client)
    /// </summary>
    public static IServiceCollection AddSpeechServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<SpeechToTextSettings>(
            configuration.GetSection(SpeechToTextSettings.SectionName));

        var speechSettings = configuration
            .GetSection(SpeechToTextSettings.SectionName)
            .Get<SpeechToTextSettings>() ?? new SpeechToTextSettings();

        services.AddHttpClient<ISpeechToTextService, WhisperSpeechToTextService>(client =>
        {
            client.BaseAddress = new Uri(speechSettings.Url);
            client.Timeout = TimeSpan.FromSeconds(speechSettings.TimeoutSeconds);
        });

        return services;
    }

    /// <summary>
    /// Registers OpenTelemetry traces and metrics (OTLP exporter -> Aspire Dashboard)
    /// </summary>
    public static IServiceCollection AddOpenTelemetryObservability(
        this IServiceCollection services, IConfiguration configuration)
    {
        var otlpEndpoint = configuration["OpenTelemetry:Endpoint"] ?? "http://localhost:4317";

        if (configuration["Privacy:MetricsFile"] is {Length:>0} path && Path.IsPathFullyQualified(path))
            services.AddSingleton(_ => new PrivacyMetrics(path));

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService("sddp-api"))
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddEntityFrameworkCoreInstrumentation()
                    .AddProcessor(new OperationalTraceProcessor())
                    .AddSource(MediatRActivitySource.Source.Name);
                // Edition sources and processors go before the exporter so they see every span.
                ConfigureEditionTracing(tracing);
                tracing.AddOtlpExporter(opts => opts.Endpoint = new Uri(otlpEndpoint));
            })
            .WithMetrics(metrics =>
            {
                metrics.AddMeter(PrivacyMetrics.Name);
                ConfigureEditionMetrics(metrics);
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddOtlpExporter(opts => opts.Endpoint = new Uri(otlpEndpoint));
            });

        return services;
    }

    // Edition extension points; the Pro build implements them under the Pro root. Without an
    // implementation the compiler drops the calls, so the Free edition ships this file unchanged.
    static partial void ConfigureEditionTracing(OpenTelemetry.Trace.TracerProviderBuilder tracing);
    static partial void ConfigureEditionMetrics(OpenTelemetry.Metrics.MeterProviderBuilder metrics);
}
