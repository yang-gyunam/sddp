using Sddp.Abstractions.Models.Specs;

namespace Sddp.Abstractions.DTOs;

/// <summary>Content YAML to decode: exactly one of edited text or original file bytes (BOM-aware).</summary>
public sealed record DecodeContentYamlDto(string? Text = null, string? ContentBase64 = null);

/// <summary>Canonical content YAML produced by an encoder.</summary>
public sealed record ContentYamlDto(string Text);

/// <summary>
/// Decoded spec content, the schemaVersion the input was written in, and diagnostics that do not
/// block the import (for Markdown: edits outside the marked sections, CRLF conversion).
/// </summary>
public sealed record SpecContentDto(
    SpecContent Content,
    int InputSchemaVersion = SpecContent.CurrentSchemaVersion,
    IReadOnlyList<string>? Diagnostics = null);

/// <summary>Decoded requirement content (see <see cref="SpecContentDto"/> for the other members).</summary>
public sealed record RequirementContentDto(
    Sddp.Abstractions.Models.Requirements.RequirementContent Content,
    int InputSchemaVersion = Sddp.Abstractions.Models.Requirements.RequirementContent.CurrentSchemaVersion,
    IReadOnlyList<string>? Diagnostics = null);

/// <summary>Decoded glossary content, its input schema version, and non-blocking diagnostics.</summary>
public sealed record GlossaryContentDto(
    Sddp.Abstractions.Models.Glossary.GlossaryContent Content,
    int InputSchemaVersion = Sddp.Abstractions.Models.Glossary.GlossaryContent.CurrentSchemaVersion,
    IReadOnlyList<string>? Diagnostics = null);
