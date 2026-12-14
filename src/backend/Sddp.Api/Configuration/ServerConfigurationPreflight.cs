using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using Sddp.Api.HealthChecks;
using Sddp.Api.Security;
using Sddp.Application.Features.Auth;
using Sddp.Infrastructure.Services;
using StackExchange.Redis;

namespace Sddp.Api.Configuration;

internal static partial class ServerConfigurationPreflight
{
    internal const string CheckOption = "--check-server-config";
    internal const string RequireOption = "--require-config-fingerprint";
    private const int SchemaVersion = 2;

    static partial void CheckEditionAuthentication(IConfiguration config, DistributionInfo distribution, string provider,
        SortedDictionary<string, string> groups, List<Issue> issues, ref bool supported);

    internal static bool IsOption(string argument) =>
        argument is CheckOption or RequireOption ||
        argument.StartsWith(CheckOption + "=", StringComparison.Ordinal) ||
        argument.StartsWith(RequireOption + "=", StringComparison.Ordinal);

    internal static Report Evaluate(WebApplicationBuilder builder, DistributionInfo distribution, string[] options,
        bool highAvailability, Issue? availabilityIssue)
    {
        var required = options.Where(option => option != CheckOption).ToArray();
        if (options.Count(option => option == CheckOption) > 1 || required.Length > 1 ||
            (required.Length == 1 && !required[0].StartsWith(RequireOption + "=", StringComparison.Ordinal)))
            return Failure("arguments", "invalid-option");

        var expected = required.SingleOrDefault()?[(RequireOption.Length + 1)..];
        if (expected is not null && (expected.Length != 64 || !expected.All(char.IsAsciiHexDigit)))
            return Failure(RequireOption, "invalid-fingerprint");

        var config = builder.Configuration;
        var environment = builder.Environment;
        var issues = new List<Issue>();
        var groups = new SortedDictionary<string, string>(StringComparer.Ordinal);
        groups["host"] = Hash(new { environment.EnvironmentName, distribution.Edition, distribution.DeploymentEnabled });
        if (availabilityIssue is not null)
            issues.Add(availabilityIssue);
        if (highAvailability)
        {
            // An unset floor keeps the fingerprint that nodes approved before the setting existed.
            groups["availability"] = HighAvailabilityConfiguration.ReadMinWorkerThreads(config) is { } minWorkerThreads
                ? Hash(new { highAvailability, minWorkerThreads })
                : Hash(highAvailability);
        }

        CheckKnownKeys("HighAvailability", "Enabled", "MinWorkerThreads");
        CheckKnownKeys("Redis", "ConnectionString", "InstanceName");
        CheckKnownKeys("Jwt", "Secret", "Issuer", "Audience", "AccessTokenExpirationMinutes", "RefreshTokenExpirationDays");

        const string databaseKey = "ConnectionStrings:DefaultConnection";
        ReadConnection(databaseKey, () =>
        {
            var database = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
            if (string.IsNullOrWhiteSpace(database.Host) || string.IsNullOrWhiteSpace(database.Database))
            {
                issues.Add(new(databaseKey, "missing-host-or-database"));
                return;
            }
            // Construction applies Npgsql's cross-setting validation without connecting to the database.
            using var connection = new NpgsqlConnection(database.ConnectionString);
            // Keep primary selection and failover behavior consistent across API nodes.
            groups["postgresql"] = Hash(new
            {
                database.Host,
                database.Port,
                database.Database,
                database.SslMode,
                TargetSessionAttributes = database.TargetSessionAttributes ?? "any",
                database.LoadBalanceHosts,
                database.HostRecheckSeconds,
                database.Timeout
            });
        });

        var requiredSchema = SchemaVersionHealthCheck.ReadRequiredVersion(config);
        if (requiredSchema < 0)
            issues.Add(new(SchemaVersionHealthCheck.RequiredVersionKey, "invalid-integer"));
        else if (requiredSchema > 0)
            groups["schema"] = Hash(requiredSchema);

        const string redisKey = "Redis:ConnectionString";
        ReadConnection(redisKey, () =>
        {
            var redis = ConfigurationOptions.Parse(ReadText(redisKey, "localhost:6379"));
            if (redis.EndPoints.Count == 0)
                issues.Add(new(redisKey, "missing-endpoint"));
            groups["redis"] = Hash(new
            {
                Endpoints = redis.EndPoints.Select(endpoint => endpoint.ToString()).ToArray(),
                Database = redis.DefaultDatabase ?? 0,
                redis.Ssl,
                redis.SslHost,
                redis.ServiceName,
                Instance = ReadText("Redis:InstanceName", "sddp:")
            });
        });

        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            var secret = config["Jwt:Secret"];
            if (string.IsNullOrWhiteSpace(secret))
                issues.Add(new("Jwt:Secret", "required"));
            else if (Encoding.UTF8.GetByteCount(secret) < ProductionSecretGuard.MinimumSecretLength)
                issues.Add(new("Jwt:Secret", "invalid-signing-key-length"));
        }
        else
        {
            foreach (var problem in ProductionSecretGuard.Inspect(config))
                issues.Add(new(problem.StartsWith("Jwt:Secret ", StringComparison.Ordinal) ? "Jwt:Secret" : databaseKey,
                    "unsafe-production-secret"));
        }
        groups["jwt"] = Hash(new
        {
            Issuer = ReadText("Jwt:Issuer", "sddp-api"),
            Audience = ReadText("Jwt:Audience", "sddp-client"),
            AccessMinutes = ReadInt("Jwt:AccessTokenExpirationMinutes", 30, int.MaxValue),
            RefreshDays = ReadInt("Jwt:RefreshTokenExpirationDays", 7, 36500)
        });

        var origins = Extensions.ServiceCollectionExtensions.ResolveAllowedOrigins(config);
        if (origins.Any(origin => !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0) || config["Cors:AllowedOrigins"] is not null)
            issues.Add(new("Cors:AllowedOrigins", "invalid-origin"));

        const string login = "Authentication:LoginProtection:";
        const string development = "Authentication:DevelopmentCredentials:";
        CheckKnownKeys(login[..^1], "TrustForwardedFor", "MaxFailedAttempts", "LockoutMinutes", "IpPermitLimit", "IpWindowSeconds");
        var allowKnownCredentials = ReadFlag(development + "AllowKnownCredentials");
        var exposure = config[development + "ExposureMode"];
        if (allowKnownCredentials && (!environment.IsDevelopment() ||
            !string.Equals(exposure, "Loopback", StringComparison.OrdinalIgnoreCase)))
            issues.Add(new(development + "AllowKnownCredentials", "requires-development-loopback"));
        groups["browserAndLogin"] = Hash(new
        {
            Origins = origins.Select(origin => origin.ToLowerInvariant()).Order(StringComparer.Ordinal).ToArray(),
            Hosts = config["AllowedHosts"] ?? "*",
            TrustForwardedFor = ReadFlag(login + "TrustForwardedFor"),
            MaxFailedAttempts = ReadInt(login + "MaxFailedAttempts", LoginSecurityPolicy.DefaultMaxFailedAttempts, 100),
            LockoutMinutes = ReadInt(login + "LockoutMinutes", LoginSecurityPolicy.DefaultLockoutMinutes, 1440),
            PermitLimit = ReadInt(login + "IpPermitLimit", 10, 1000),
            WindowSeconds = ReadInt(login + "IpWindowSeconds", 60, 3600),
            allowKnownCredentials
        });

        var authenticationProvider = config["Authentication:Provider"] ?? "db";
        if (authenticationProvider != "db")
        {
            var supported = false;
            CheckEditionAuthentication(config, distribution, authenticationProvider, groups, issues, ref supported);
            if (!supported)
                issues.Add(new("Authentication:Provider", "unsupported-provider"));
        }

        var checkout = ReadPath("Git:RepoRoot", new GitRepositoryOptions().RepoRoot);
        var descriptors = ReadPath("ArtifactDescriptor:Root", new ArtifactDescriptorOptions().Root);
        var keys = ReadPath("Git:CredentialKeyPath", "data/git-credential-keys");
        if (PathsOverlap(checkout, descriptors) || PathsOverlap(checkout, keys) || PathsOverlap(descriptors, keys))
            issues.Add(new("storage", "overlapping-paths"));
        groups["storage"] = Hash(new { checkout, descriptors, keys });
        groups["features"] = Hash(new
        {
            Speech = ReadFlag("FeatureFlags:Speech:Enabled"),
            ArtifactMaintenance = ReadFlag("FeatureFlags:Artifacts:MaintenanceEnabled"),
            AuthenticationSettings = ReadFlag("FeatureFlags:SystemConfig:AuthenticationEnabled"),
            PerformanceSettings = ReadFlag("FeatureFlags:SystemConfig:PerformanceEnabled")
        });

        if (issues.Count != 0)
            return new(SchemaVersion, null, [], issues.Distinct().ToArray());

        var fingerprint = Hash(new { SchemaVersion, groups });
        if (expected is not null && !string.Equals(expected, fingerprint, StringComparison.OrdinalIgnoreCase))
            issues.Add(new(RequireOption, "fingerprint-mismatch"));
        return new(SchemaVersion, fingerprint, groups, issues.ToArray());

        void CheckKnownKeys(string section, params string[] known)
        {
            if (config.GetSection(section).GetChildren().Any(child => !known.Contains(child.Key, StringComparer.OrdinalIgnoreCase)))
                issues.Add(new(section, "unknown-setting"));
        }

        void ReadConnection(string key, Action read)
        {
            try { read(); }
            catch (Exception error) when (error is ArgumentException or FormatException or OverflowException or NotSupportedException)
            { issues.Add(new(key, "invalid-connection")); }
        }

        string ReadText(string key, string fallback)
        {
            var value = config[key] ?? fallback;
            if (string.IsNullOrWhiteSpace(value))
                issues.Add(new(key, "required"));
            return value;
        }

        int ReadInt(string key, int fallback, int maximum)
        {
            var value = config[key];
            if (value is null) return fallback;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) &&
                number >= 1 && number <= maximum)
                return number;
            issues.Add(new(key, "invalid-integer"));
            return fallback;
        }

        bool ReadFlag(string key)
        {
            var value = config[key];
            if (value is null) return false;
            if (bool.TryParse(value, out var flag)) return flag;
            issues.Add(new(key, "invalid-boolean"));
            return false;
        }

        string? ReadPath(string key, string fallback)
        {
            try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(ReadText(key, fallback))); }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
            { issues.Add(new(key, "invalid-path")); return null; }
        }
    }

    private static bool PathsOverlap(string? first, string? second) =>
        first is not null && second is not null && (ContainsPath(first, second) || ContainsPath(second, first));

    private static bool ContainsPath(string parent, string candidate)
    {
        var relative = Path.GetRelativePath(parent, candidate);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static string Hash<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    internal static Report Failure(string key, string code) => new(SchemaVersion, null, [], [new(key, code)]);

    internal sealed record Issue(string Key, string Code);

    internal sealed record Report(int SchemaVersion, string? Fingerprint, SortedDictionary<string, string> GroupFingerprints, Issue[] Issues)
    {
        public bool Valid => Issues.Length == 0;

        internal void Write()
        {
            Console.WriteLine(JsonSerializer.Serialize(this, JsonSerializerOptions.Web));
            Environment.ExitCode = Valid ? 0 : 2;
        }
    }
}
