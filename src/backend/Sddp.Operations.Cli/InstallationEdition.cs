using System.Text.Json;

namespace Sddp.Operations.Cli;

internal static class InstallationEdition
{
    internal static int Validate(string directory, string expectedEdition)
    {
        try
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "sddp.config.json")));
            var root = manifest.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var schema) ||
                schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version != 1 ||
                !root.TryGetProperty("edition", out var edition) || edition.ValueKind != JsonValueKind.String ||
                edition.GetString() is not ("free" or "ai"))
            {
                return OperationsApi.Fail(2, "Invalid SDDP release edition in sddp.config.json.");
            }

            return edition.GetString() == expectedEdition
                ? 0
                : OperationsApi.Fail(2, "Use the sddp-cli package for this release edition.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return OperationsApi.Fail(2, "Could not read the SDDP release edition from sddp.config.json.");
        }
    }
}
