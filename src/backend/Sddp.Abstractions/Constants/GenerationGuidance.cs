namespace Sddp.Abstractions.Constants;

/// <summary>
/// What the API tells a caller who asks it to generate artifacts. Generation runs outside the HTTP
/// API, and whether an installation includes the generation tool depends on the edition, so the
/// edition registers its own instance. <see cref="Shared"/> describes an installation without it.
/// </summary>
public sealed record GenerationGuidance(string RegenerationUnavailableMessage)
{
    public static GenerationGuidance Shared { get; } = new(
        "Artifact regeneration is not available over HTTP. Generation tools are not included in this "
        + "installation. Contact your deployment operator for separately managed generation; this API "
        + "displays artifacts already produced.");
}
