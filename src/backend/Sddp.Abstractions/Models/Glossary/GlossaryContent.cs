namespace Sddp.Abstractions.Models.Glossary;

/// <summary>Glossary content shared by the Form, YAML, and Markdown.</summary>
public sealed record GlossaryContent(
    int SchemaVersion,
    string Kind,
    GlossaryContentSource Source,
    GlossaryContentFields Fields)
{
    public const int CurrentSchemaVersion = 1;
    public const string GlossaryKind = "sddp.glossary";

    public static GlossaryContent Create(GlossaryContentSource source, GlossaryContentFields fields) =>
        new(CurrentSchemaVersion, GlossaryKind, source, fields);

    /// <summary>Represent absent values with empty strings or lists, without trimming content.</summary>
    public GlossaryContent Normalize()
    {
        var source = Source ?? new GlossaryContentSource("");
        var fields = Fields ?? GlossaryContentFields.Empty;
        return this with
        {
            Source = source with { Term = source.Term ?? "" },
            Fields = fields with
            {
                Definition = fields.Definition ?? "",
                Category = fields.Category ?? "",
                Synonyms = fields.Synonyms ?? "",
                Abbreviation = fields.Abbreviation ?? "",
                UsageExamples = fields.UsageExamples ?? [],
                RelatedTermIds = fields.RelatedTermIds ?? [],
                Source = fields.Source ?? "",
                SourceSpecId = fields.SourceSpecId ?? "",
                SourceConversationId = fields.SourceConversationId ?? "",
                SourceRequirementId = fields.SourceRequirementId ?? "",
                OwnerUserId = fields.OwnerUserId ?? "",
            },
        };
    }
}

/// <summary>Name and optional identity of the exported glossary term.</summary>
public sealed record GlossaryContentSource(
    string Term,
    string? TermId = null,
    string? Version = null,
    string? Status = null);

/// <summary>Editable values. References use GUIDs, or an empty string for an absent single reference.</summary>
public sealed record GlossaryContentFields(
    string Definition,
    string Category,
    string Synonyms,
    string Abbreviation,
    IReadOnlyList<string> UsageExamples,
    IReadOnlyList<string> RelatedTermIds,
    string Source,
    string SourceSpecId,
    string SourceConversationId,
    string SourceRequirementId,
    string OwnerUserId)
{
    internal static GlossaryContentFields Empty { get; } = new("", "", "", "", [], [], "", "", "", "", "");
}
