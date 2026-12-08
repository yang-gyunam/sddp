using System.CommandLine;
using System.CommandLine.Invocation;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sddp.Operations.Cli;

internal static partial class OperationsApi
{
    internal delegate Task<Credential> CredentialSource(InvocationContext context, HttpClient client,
        Uri origin, Guid tenantId, CancellationToken cancellationToken);

    internal sealed record Credential(string? Token, int ExitCode)
    {
        public override string ToString() => nameof(Credential);
    }

    internal static CredentialSource ConfigureCredentials(Command group, Command? offline = null)
    {
        CredentialSource source = ReadTokenAsync;
        ConfigureEditionCredentials(group, offline, ref source);
        return source;
    }

    static partial void ConfigureEditionCredentials(Command group, Command? offline, ref CredentialSource source);

    internal static async Task<int> InvokeAsync(InvocationContext context, Uri? origin, Guid tenantId,
        HttpMethod method, string path, object? body, string resource, bool arrayResult = false,
        CredentialSource? credentials = null)
    {
        if (origin is null || !origin.IsAbsoluteUri || origin.Host.Length == 0 ||
            origin.UserInfo.Length != 0 || origin.Fragment.Length != 0 || origin.Query.Length != 0 ||
            (origin.Scheme != Uri.UriSchemeHttps && !(origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback)))
            return Fail(2, "Use an HTTPS server URL or a loopback HTTP URL without credentials, a query or a fragment.");

        if (tenantId == Guid.Empty)
            return Fail(2, "A tenant ID is required.");

        var cancellation = context.GetCancellationToken();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            { Timeout = TimeSpan.FromMinutes(5) };

        try
        {
            var credential = await (credentials ?? ReadTokenAsync)(context, client, origin, tenantId, cancellation);
            if (credential.Token is not { } token)
                return credential.ExitCode;

            using var request = new HttpRequestMessage(method, origin.AbsoluteUri.TrimEnd('/') + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("X-Tenant-Id", tenantId.ToString("D"));
            if (body is not null)
                request.Content = JsonContent.Create(body);

            using var response = await client.SendAsync(request, cancellation);
            if (!response.IsSuccessStatusCode)
            {
                var code = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => 3,
                    HttpStatusCode.NotFound => 4,
                    HttpStatusCode.Conflict => 5,
                    _ => 1
                };
                return Fail(code, $"{resource} request failed (HTTP {(int)response.StatusCode}).");
            }

            using var payload = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellation);
            if (payload?.RootElement is not { ValueKind: JsonValueKind.Object } envelope ||
                !envelope.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True ||
                !envelope.TryGetProperty("data", out var data) ||
                data.ValueKind != (arrayResult ? JsonValueKind.Array : JsonValueKind.Object))
                return Fail(1, $"The server did not return a {resource.ToLowerInvariant()} result.");

            Console.Out.WriteLine(data.GetRawText());
            return 0;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException)
        {
            return Fail(1, $"{resource} request did not complete. Check the connection and current state before retrying.");
        }
    }

    private static async Task<Credential> ReadTokenAsync(InvocationContext context, HttpClient client, Uri origin,
        Guid tenantId, CancellationToken cancellationToken)
    {
        if (!Console.IsInputRedirected)
            return new(null, Fail(2, "Pipe an SDDP access token to standard input."));

        var token = (await Console.In.ReadLineAsync(cancellationToken))?.Trim();
        return string.IsNullOrEmpty(token) || token.Any(char.IsWhiteSpace)
            ? new(null, Fail(2, "Provide one access token on standard input."))
            : new(token, 0);
    }

    internal static int Fail(int code, string message)
    {
        Console.Error.WriteLine(message);
        return code;
    }
}
