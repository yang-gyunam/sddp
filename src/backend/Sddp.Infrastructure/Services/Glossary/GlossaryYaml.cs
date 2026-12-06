using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Models.Glossary;
using Sddp.Abstractions.ValueObjects;
using Sddp.Infrastructure.Services.Content;
using YamlDotNet.RepresentationModel;

namespace Sddp.Infrastructure.Services.Glossary;

/// <summary>Strict glossary YAML codec for schema version 1.</summary>
public static class GlossaryYaml
{
    public static GlossaryContent Read(string yaml) => ReadAny(yaml, out _);

    public static GlossaryContent ReadAny(string yaml, out int inputSchemaVersion)
    {
        var (version, root) = ContentYaml.ReadEnvelope(yaml, GlossaryContent.GlossaryKind, GlossaryContent.CurrentSchemaVersion);
        inputSchemaVersion = version;

        var source = ReadSource(root.Map("source"));
        var map = root.Map("fields");
        var fields = new GlossaryContentFields(
            map.String("definition"), map.String("category"), map.String("synonyms"), map.String("abbreviation"),
            ReadStrings(map.Sequence("usageExamples"), "fields.usageExamples"),
            ReadStrings(map.Sequence("relatedTermIds"), "fields.relatedTermIds"),
            map.String("source"), map.String("sourceSpecId"), map.String("sourceConversationId"),
            map.String("sourceRequirementId"), map.String("ownerUserId"));
        map.RejectUnknown();
        root.RejectUnknown();
        var content = GlossaryContent.Create(source, fields);
        Validate(content);
        return content;
    }

    public static string Write(GlossaryContent content)
    {
        content = PrepareWrite(content);
        var writer = new ContentYamlWriter();
        writer.Int(0, "schemaVersion", content.SchemaVersion);
        writer.String(0, "kind", content.Kind);
        writer.Key(0, "source");
        WriteSource(writer, 2, content.Source);

        var fields = content.Fields;
        writer.Key(0, "fields");
        writer.String(2, "definition", fields.Definition);
        writer.String(2, "category", fields.Category);
        writer.String(2, "synonyms", fields.Synonyms);
        writer.String(2, "abbreviation", fields.Abbreviation);
        WriteList(writer, "usageExamples", fields.UsageExamples);
        WriteList(writer, "relatedTermIds", fields.RelatedTermIds);
        writer.String(2, "source", fields.Source);
        writer.String(2, "sourceSpecId", fields.SourceSpecId);
        writer.String(2, "sourceConversationId", fields.SourceConversationId);
        writer.String(2, "sourceRequirementId", fields.SourceRequirementId);
        writer.String(2, "ownerUserId", fields.OwnerUserId);

        var yaml = writer.ToString();
        if (!Equivalent(content, Read(yaml)))
            throw new InvalidOperationException("Glossary YAML encoder produced different content on readback.");
        return yaml;
    }

    /// <summary>Compares all text and list values in their original order.</summary>
    public static bool Equivalent(GlossaryContent left, GlossaryContent right)
    {
        var a = left.Fields;
        var b = right.Fields;
        return left.SchemaVersion == right.SchemaVersion && left.Kind == right.Kind && left.Source == right.Source
            && a.Definition == b.Definition && a.Category == b.Category && a.Synonyms == b.Synonyms
            && a.Abbreviation == b.Abbreviation && a.UsageExamples.SequenceEqual(b.UsageExamples, StringComparer.Ordinal)
            && a.RelatedTermIds.SequenceEqual(b.RelatedTermIds, StringComparer.Ordinal)
            && a.Source == b.Source && a.SourceSpecId == b.SourceSpecId && a.SourceConversationId == b.SourceConversationId
            && a.SourceRequirementId == b.SourceRequirementId && a.OwnerUserId == b.OwnerUserId;
    }

    internal static GlossaryContent PrepareWrite(GlossaryContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Kind != GlossaryContent.GlossaryKind)
            throw new InvalidDataException($"Expected kind '{GlossaryContent.GlossaryKind}', found '{content.Kind}'.");
        if (content.SchemaVersion != GlossaryContent.CurrentSchemaVersion)
            throw Unsupported(content.SchemaVersion);
        content = content.Normalize();
        Validate(content);
        return content;
    }

    internal static InvalidDataException Unsupported(int version) => new(
        $"{ContentYaml.UnsupportedSchema}: {GlossaryContent.GlossaryKind} schemaVersion {version} is not supported (supported: 1).");

    internal static GlossaryContentSource ReadSource(StrictMap map)
    {
        var source = new GlossaryContentSource(map.String("term"), map.OptionalString("termId"),
            map.OptionalString("version"), map.OptionalString("status"));
        map.RejectUnknown();
        return source;
    }

    internal static void WriteSource(ContentYamlWriter writer, int indent, GlossaryContentSource source)
    {
        writer.String(indent, "term", source.Term);
        if (source.TermId is not null) writer.String(indent, "termId", source.TermId);
        if (source.Version is not null) writer.String(indent, "version", source.Version);
        if (source.Status is not null) writer.String(indent, "status", source.Status);
    }

    internal static string[] ReadStrings(IReadOnlyList<YamlNode> nodes, string key) =>
        nodes.Select((node, i) => ContentYaml.ReadString(node, $"{key}[{i}]")).ToArray();

    internal static void Validate(GlossaryContent content)
    {
        var source = content.Source;
        if (source.TermId is { } termId) RequireId(termId, "source.termId");
        if (source.Version is { } version && (!SemanticVersion.TryParse(version, out var parsed) || parsed.ToString() != version))
            throw new InvalidDataException("Expected 'source.version' in major.minor.patch form.");
        if (source.Status is { } status && !Enum.GetNames<GlossaryTermStatus>().Contains(status, StringComparer.Ordinal))
            throw new InvalidDataException($"Unknown 'source.status' '{status}'.");

        var fields = content.Fields;
        if (!Enum.GetNames<TermCategory>().Contains(fields.Category, StringComparer.Ordinal))
            throw new InvalidDataException($"Unknown 'fields.category' '{fields.Category}'.");
        if (fields.UsageExamples.Any(value => value is null))
            throw new InvalidDataException("Expected strings in 'fields.usageExamples'.");
        for (var i = 0; i < fields.RelatedTermIds.Count; i++)
            RequireId(fields.RelatedTermIds[i], $"fields.relatedTermIds[{i}]");
        foreach (var (name, value) in new[]
                 {
                     ("sourceSpecId", fields.SourceSpecId), ("sourceConversationId", fields.SourceConversationId),
                     ("sourceRequirementId", fields.SourceRequirementId), ("ownerUserId", fields.OwnerUserId),
                 })
        {
            if (value.Length != 0) RequireId(value, $"fields.{name}");
        }
    }

    private static void RequireId(string value, string key)
    {
        if (!Guid.TryParseExact(value, "D", out var id) || id == Guid.Empty)
            throw new InvalidDataException($"Expected a GUID for '{key}'.");
    }

    private static void WriteList(ContentYamlWriter writer, string key, IReadOnlyList<string> values)
    {
        if (values.Count == 0)
        {
            writer.EmptyList(2, key);
            return;
        }
        writer.Key(2, key);
        foreach (var value in values)
            writer.ItemString(4, value);
    }
}
