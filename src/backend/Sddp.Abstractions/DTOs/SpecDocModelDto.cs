namespace Sddp.Abstractions.DTOs;

/// <summary>
/// Content of a spec Doc page: the stored detail, sanitized HTML for each Markdown field, the
/// sign-offs table, and when the model was produced (printed in the footer).
/// </summary>
public sealed record SpecDocModelDto(
    SpecDetailDto Spec,
    IReadOnlyDictionary<string, string> Html,
    IReadOnlyList<SignOffDto> SignOffs,
    DateTimeOffset GeneratedAt);
