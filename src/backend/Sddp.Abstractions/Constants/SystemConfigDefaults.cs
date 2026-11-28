namespace Sddp.Abstractions.Constants;

/// <summary>
/// Values the system settings fall back to when no configuration row sets them. <see cref="Shared"/>
/// describes an installation without AI; an edition registers its own instance to replace it.
/// </summary>
public sealed record SystemConfigDefaults(
    string DefaultLocale,
    string DefaultTimezone,
    string AiProvider,
    string AiModel,
    string AiEndpoint,
    int AiMaxTokens,
    decimal AiTemperature)
{
    public static SystemConfigDefaults Shared { get; } = new(
        DefaultLocale: "en-US",
        DefaultTimezone: "UTC",
        AiProvider: "Disabled",
        AiModel: string.Empty,
        AiEndpoint: string.Empty,
        AiMaxTokens: 0,
        AiTemperature: 0m);
}
