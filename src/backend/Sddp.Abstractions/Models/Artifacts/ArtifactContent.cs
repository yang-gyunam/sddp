namespace Sddp.Abstractions.Models.Artifacts;

/// <summary>Artifact tracking metadata shared by the Form, YAML, and Markdown.</summary>
public sealed record ArtifactContent(
    int SchemaVersion,
    string Kind,
    ArtifactContentSource Source,
    ArtifactContentFields Fields)
{
    public const int CurrentSchemaVersion = 1;
    public const string ArtifactKind = "sddp.artifact";

    public static ArtifactContent Create(ArtifactContentSource source, ArtifactContentFields fields) =>
        new(CurrentSchemaVersion, ArtifactKind, source, fields);
}

/// <summary>Optional identity of the exported artifact. Never applied to the target row.</summary>
public sealed record ArtifactContentSource(string? ArtifactId = null, string? UpdatedAt = null);

/// <summary>Editable tracking fields. An empty reference denotes an unset value.</summary>
public sealed record ArtifactContentFields(
    string ArtifactPath,
    string ArtifactType,
    string EntityName,
    string SpecId,
    string GlossaryTermId,
    string SourceConversationId,
    string SourceRequirementId,
    string OwnerUserId);
