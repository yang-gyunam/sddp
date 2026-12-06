namespace Sddp.Abstractions.DTOs;

/// <summary>Markdown fields to render for a Doc page, keyed by field name.</summary>
public sealed record DocMarkdownRequestDto(IReadOnlyDictionary<string, string?>? Fields);

/// <summary>Sanitized HTML for each requested field.</summary>
public sealed record DocMarkdownResponseDto(IReadOnlyDictionary<string, string> Html);
