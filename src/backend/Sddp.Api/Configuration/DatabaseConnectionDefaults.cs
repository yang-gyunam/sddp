using System.Data.Common;

namespace Sddp.Api.Configuration;

/// <summary>
/// Npgsql 10 tries GSSAPI session encryption first (<c>GSS Encryption Mode=Prefer</c>) whenever the native
/// GSSAPI library loads, and the API image ships it. Every new physical connection then makes a synchronous
/// Kerberos call on a thread-pool thread; where reverse DNS for the database address is slow it blocks for
/// seconds and starves a small host. SDDP does not use Kerberos for PostgreSQL, so an unset mode becomes
/// <c>Disable</c>. A mode in the connection string or in <c>PGGSSENCMODE</c> is left as the operator set it.
/// </summary>
internal static class DatabaseConnectionDefaults
{
    internal const string Key = "ConnectionStrings:DefaultConnection";
    internal const string EnvironmentVariable = "PGGSSENCMODE";
    internal const string DisableSetting = "GSS Encryption Mode=Disable";

    /// <summary>Adds the default as the last configuration source, so every reader of the key sees it.</summary>
    internal static void Apply(ConfigurationManager configuration, Func<string, string?>? environment = null)
    {
        var current = configuration[Key];
        var value = WithDefault(current, (environment ?? Environment.GetEnvironmentVariable)(EnvironmentVariable));
        if (!string.Equals(value, current, StringComparison.Ordinal))
            configuration.AddInMemoryCollection([new KeyValuePair<string, string?>(Key, value)]);
    }

    internal static string? WithDefault(string? connection, string? environmentMode)
    {
        if (string.IsNullOrWhiteSpace(connection) || !string.IsNullOrWhiteSpace(environmentMode))
            return connection;
        var parsed = new DbConnectionStringBuilder();
        try
        {
            parsed.ConnectionString = connection;
        }
        catch (ArgumentException)
        {
            // Left unchanged so the existing startup validation reports the malformed value.
            return connection;
        }
        foreach (string keyword in parsed.Keys)
        {
            if (keyword.Replace(" ", "", StringComparison.Ordinal)
                .Equals("GssEncryptionMode", StringComparison.OrdinalIgnoreCase))
                return connection;
        }
        return connection.TrimEnd().TrimEnd(';') + ";" + DisableSetting;
    }
}
