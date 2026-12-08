using System.Security.Cryptography;
using System.Text;
using Sddp.Api.Extensions;
using Sddp.Api.Services;

namespace Sddp.Api.Security;

// Runs in a one-time installer container before the application database is provisioned.
internal static class InitialAdminPassword
{
    internal const string Command = "--prepare-initial-admin-password";

    internal static async Task<int> PrepareAsync(ReadOnlyMemory<string> args, WebApplicationBuilder builder)
    {
        const string passwordInput = "--admin-password-stdin";
        const string seedTest = "--seed-test";
        if (args.Span.ContainsAnyExcept(passwordInput, seedTest))
            return Reject("Unsupported initial administrator preparation option.");

        var readPassword = args.Span.Contains(passwordInput);
        var evaluation = DevelopmentCredentialGuard.IsKnownCredentialAllowed(builder.Environment, builder.Configuration);
        IAuthenticationProvider provider;
        try
        {
            ProductionSecretGuard.EnsureSafe(builder.Environment, builder.Configuration);
            provider = SddpAuthenticationExtensions.ResolveProvider(builder.Configuration);
        }
        catch (InvalidOperationException error)
        {
            return Reject(error.Message);
        }
        if (args.Span.Contains(seedTest) && !evaluation)
            return Reject("Test data is available only in the loopback Development profile.");
        if (readPassword && !provider.AllowsInitialLocalPassword)
            return Reject("The configured external provider authenticates the first administrator.");
        if (!readPassword && evaluation)
            return 0;
        if (!readPassword && provider.UsesPasswordSignIn)
            return Reject("Provide the initial administrator password through --admin-password-stdin.");

        var password = readPassword
            ? await Console.In.ReadLineAsync()
            : Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        // BCrypt verifies at most 72 bytes. Reject longer input instead of ignoring its suffix.
        if (string.IsNullOrWhiteSpace(password) || password.Contains('\0') ||
            password.EnumerateRunes().Count() < 15 || Encoding.UTF8.GetByteCount(password) > 72)
            return Reject("Use an initial administrator password of at least 15 characters and at most 72 UTF-8 bytes.");

        Console.Out.WriteLine(new BcryptPasswordHasher().Hash(password));
        return 0;
    }

    private static int Reject(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }
}
