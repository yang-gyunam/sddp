namespace Sddp.Abstractions.Models.Requirements;

/// <summary>
/// Requirement content model shared by the Form, YAML and Markdown representations.
/// Formats convert only through this model.
/// </summary>
public sealed record RequirementContent(
    int SchemaVersion,
    string Kind,
    RequirementContentSource Source,
    RequirementContentFields Fields)
{
    public const int CurrentSchemaVersion = 1;
    public const string RequirementKind = "sddp.requirement";

    public static RequirementContent Create(RequirementContentSource source, RequirementContentFields fields) =>
        new(CurrentSchemaVersion, RequirementKind, source, fields);

    /// <summary>Missing strings become empty strings; every other string is kept exactly.</summary>
    public RequirementContent Normalize()
    {
        var f = Fields ?? RequirementContentFields.Empty;
        var s = Source ?? new RequirementContentSource("");
        return this with
        {
            Source = s with { Code = s.Code ?? "" },
            Fields = new RequirementContentFields(f.Title ?? "", f.Description ?? "", f.Priority ?? "",
                f.OwnerUserId ?? "", f.ConversationId ?? "", f.ParentId ?? ""),
        };
    }
}

/// <summary>Server-owned identity of the exported requirement. Only <see cref="Code"/> exists for a new one.</summary>
public sealed record RequirementContentSource(
    string Code,
    string? RequirementId = null,
    string? Version = null,
    string? Status = null,
    string? Level = null);

/// <summary>
/// Form fields. Strings are preserved exactly; <see cref="Priority"/> is a <c>RequirementPriority</c> name and
/// the references are ids or <c>""</c>.
/// </summary>
public sealed record RequirementContentFields(
    string Title,
    string Description,
    string Priority,
    string OwnerUserId,
    string ConversationId,
    string ParentId)
{
    public static RequirementContentFields Empty { get; } = new("", "", "", "", "", "");
}
