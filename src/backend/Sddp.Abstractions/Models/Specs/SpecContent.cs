using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.ValueObjects;

namespace Sddp.Abstractions.Models.Specs;

/// <summary>
/// Spec content model shared by the Form, YAML and Markdown representations
/// Formats convert only through this model.
/// </summary>
public sealed record SpecContent(int SchemaVersion, string Kind, SpecContentSource Source, SpecContentFields Fields)
{
    public const int CurrentSchemaVersion = 1;
    public const string SpecKind = "sddp.spec";

    public static SpecContent Create(SpecContentSource source, SpecContentFields fields) =>
        new(CurrentSchemaVersion, SpecKind, source, fields);

    /// <summary>Form values for a new spec (create form).</summary>
    public static SpecContent FromCreate(CreateSpecDto dto) => Create(
        new SpecContentSource(dto.Code ?? ""),
        new SpecContentFields(dto.Title, dto.Description, dto.Decision, dto.Context, dto.Scope, dto.OutOfScope,
            dto.Definitions, dto.AcceptanceCriteria, dto.AcceptanceConditions ?? [], SpecContentFields.OwnerEntries(dto.Owners),
            dto.ReviewTrigger, dto.RequirementId ?? "", dto.BornFromConversationId ?? "")).Normalize();

    /// <summary>Form values for an existing spec (edit form), with the server-owned source.</summary>
    public static SpecContent FromUpdate(SpecContentSource source, UpdateSpecDto dto) => Create(
        source,
        new SpecContentFields(dto.Title, dto.Description, dto.Decision, dto.Context, dto.Scope, dto.OutOfScope,
            dto.Definitions, dto.AcceptanceCriteria, dto.AcceptanceConditions ?? [], SpecContentFields.OwnerEntries(dto.Owners),
            dto.ReviewTrigger, dto.RequirementId ?? "", dto.BornFromConversationId ?? "")).Normalize();

    public CreateSpecDto ToCreateDto()
    {
        var f = Fields;
        return new CreateSpecDto(Source.Code, f.Title, f.Description, f.Decision, f.Context, f.Scope, f.OutOfScope,
            f.Definitions, f.AcceptanceCriteria, f.OwnersCsv(), f.ReviewTrigger, Reference(f.RequirementId),
            Reference(f.BornFromConversationId), f.AcceptanceConditions.ToArray());
    }

    public UpdateSpecDto ToUpdateDto(string? expectedVersion)
    {
        var f = Fields;
        return new UpdateSpecDto(f.Title, f.Description, f.Decision, f.Context, f.Scope, f.OutOfScope, f.Definitions,
            f.AcceptanceCriteria, f.OwnersCsv(), f.ReviewTrigger, Reference(f.RequirementId),
            Reference(f.BornFromConversationId), f.AcceptanceConditions.ToArray(), expectedVersion);
    }

    /// <summary>
    /// Apply the only normalizations the contract allows: missing strings become empty strings
    /// and owners follow <see cref="SpecOwners"/>. Every other string is kept exactly.
    /// </summary>
    public SpecContent Normalize()
    {
        var f = Fields ?? SpecContentFields.Empty;
        var s = Source ?? new SpecContentSource("");
        return this with
        {
            Source = s with { Code = s.Code ?? "" },
            Fields = new SpecContentFields(f.Title ?? "", f.Description ?? "", f.Decision ?? "", f.Context ?? "",
                f.Scope ?? "", f.OutOfScope ?? "", f.Definitions ?? "", f.AcceptanceCriteria ?? "",
                (f.AcceptanceConditions ?? []).ToArray(), SpecContentFields.OwnerEntries(f.Owners),
                f.ReviewTrigger ?? "", f.RequirementId ?? "", f.BornFromConversationId ?? "")
        };
    }

    private static string? Reference(string value) => value.Length == 0 ? null : value;
}

/// <summary>Server-owned identity of the exported spec. Only <see cref="Code"/> exists for a new spec.</summary>
public sealed record SpecContentSource(string Code, string? SpecId = null, string? Version = null, string? Status = null);

/// <summary>Form fields. Strings are preserved exactly; owners are normalized by <see cref="SpecOwners"/>.</summary>
public sealed record SpecContentFields(
    string Title,
    string Description,
    string Decision,
    string Context,
    string Scope,
    string OutOfScope,
    string Definitions,
    string AcceptanceCriteria,
    IReadOnlyList<SpecAcceptanceConditionDto> AcceptanceConditions,
    IReadOnlyList<string> Owners,
    string ReviewTrigger,
    string RequirementId,
    string BornFromConversationId)
{
    public static SpecContentFields Empty { get; } = new("", "", "", "", "", "", "", "", [], [], "", "", "");

    public string OwnersCsv() => SpecOwners.FromEntries(Owners).ToCsv();

    internal static IReadOnlyList<string> OwnerEntries(string? csv) => SpecOwners.FromCsv(csv).GetEntries();

    // An entry may itself contain a comma; the stored CSV would split it, so split it here too.
    internal static IReadOnlyList<string> OwnerEntries(IEnumerable<string>? entries) =>
        OwnerEntries(SpecOwners.FromEntries(entries).ToCsv());
}
