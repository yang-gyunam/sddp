using System.Text.Json;

namespace Sddp.Abstractions.Models.Knowledge;

public sealed record KnowledgeContentSource(string? PageId = null, int? Revision = null);

public sealed record KnowledgeContentFields(
    string Title,
    string Slug,
    IReadOnlyList<string> Tags,
    JsonElement Content);

public sealed record KnowledgeContent(
    int SchemaVersion,
    string Kind,
    KnowledgeContentSource Source,
    KnowledgeContentFields Fields)
{
    public const int CurrentSchemaVersion = 1;
    public const string KnowledgeKind = "sddp.knowledge";

    public static KnowledgeContent Create(KnowledgeContentSource source, KnowledgeContentFields fields) =>
        new(CurrentSchemaVersion, KnowledgeKind, source, fields);
}
