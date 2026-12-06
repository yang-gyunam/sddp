using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sddp.Abstractions.Models.Knowledge;
using Sddp.Infrastructure.Services.Content;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Sddp.Infrastructure.Services.Knowledge;

/// <summary>Knowledge metadata and a JSON-compatible TipTap document in the common YAML envelope.</summary>
public static partial class KnowledgeYaml
{
    // A JSON document can nest to 64 levels and the YAML envelope adds two mappings.
    private const int EnvelopeDepth = 66;
    private const int MaximumContentBytes = 1_000_000;

    public static KnowledgeContent ReadAny(string yaml, out int inputSchemaVersion)
    {
        var (version, root) = ContentYaml.ReadEnvelope(yaml, KnowledgeContent.KnowledgeKind, KnowledgeContent.CurrentSchemaVersion, EnvelopeDepth);
        inputSchemaVersion = version;
        var source = ReadSource(root.Map("source"));
        var fields = root.Map("fields");
        var content = KnowledgeContent.Create(source, new(
            fields.String("title"), fields.String("slug"), ReadTags(fields.Take("tags")), ReadBody(fields.Take("content"))));
        fields.RejectUnknown();
        root.RejectUnknown();
        Validate(content);
        return content;
    }

    public static string Write(KnowledgeContent content)
    {
        Validate(content);
        var writer = new ContentYamlWriter();
        writer.Int(0, "schemaVersion", content.SchemaVersion);
        writer.String(0, "kind", content.Kind);
        if (content.Source is { PageId: null, Revision: null })
            writer.EmptyMap(0, "source");
        else
        {
            writer.Key(0, "source");
            WriteSource(writer, content.Source);
        }
        writer.Key(0, "fields");
        writer.String(2, "title", content.Fields.Title);
        writer.String(2, "slug", content.Fields.Slug);
        WriteTags(writer, 2, "tags", content.Fields.Tags);

        var yaml = writer.ToString() + "  content: " + WriteBody(content.Fields.Content, escapeMarkup: false) + "\n";
        ContentYaml.DecodeInput(yaml, null);
        if (!Equivalent(content, ReadAny(yaml, out _)))
            throw new InvalidDataException("Knowledge YAML cannot represent the supplied content exactly.");
        return yaml;
    }

    internal static void RequireVersion(int version)
    {
        if (version != KnowledgeContent.CurrentSchemaVersion)
            throw new InvalidDataException($"{ContentYaml.UnsupportedSchema}: Unsupported Knowledge schema version {version}.");
    }

    internal static KnowledgeContentSource ReadSource(StrictMap source)
    {
        var result = new KnowledgeContentSource(source.OptionalString("pageId"),
            source.Has("revision") ? source.Int("revision") : null);
        source.RejectUnknown();
        return result;
    }

    internal static void WriteSource(ContentYamlWriter writer, KnowledgeContentSource source)
    {
        if (source.PageId is { } pageId) writer.String(2, "pageId", pageId);
        if (source.Revision is { } revision) writer.Int(2, "revision", revision);
    }

    internal static void WriteTags(ContentYamlWriter writer, int indent, string key, IReadOnlyList<string> tags)
    {
        if (tags.Count == 0)
            writer.EmptyList(indent, key);
        else
        {
            writer.Key(indent, key);
            foreach (var tag in tags) writer.ItemString(indent + 2, tag);
        }
    }

    internal static IReadOnlyList<string> ReadTags(YamlNode node) =>
        ContentYaml.ReadSequence(node, "tags").Select(item => ContentYaml.ReadString(item, "tag")).ToArray();

    internal static JsonElement ReadBodySection(string text) => ReadBody(ContentYaml.ReadDocument(text, EnvelopeDepth - 2));

    private static JsonElement ReadBody(YamlNode node)
    {
        using var output = new MemoryStream();
        using (var json = new Utf8JsonWriter(output))
            WriteJson(node, json);
        using var document = JsonDocument.Parse(output.ToArray());
        return document.RootElement.Clone();
    }

    private static void WriteJson(YamlNode node, Utf8JsonWriter writer)
    {
        switch (node)
        {
            case YamlMappingNode map:
                ContentYaml.CheckCollectionTag(map, "map", "content");
                writer.WriteStartObject();
                var keys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (key, child) in map.Children)
                {
                    var name = ContentYaml.ReadString(key, "content key");
                    if (!keys.Add(name)) throw new InvalidDataException($"Duplicate Knowledge content key '{name}'.");
                    writer.WritePropertyName(name);
                    WriteJson(child, writer);
                }
                writer.WriteEndObject();
                break;
            case YamlSequenceNode sequence:
                writer.WriteStartArray();
                foreach (var child in ContentYaml.ReadSequence(sequence, "content"))
                    WriteJson(child, writer);
                writer.WriteEndArray();
                break;
            case YamlScalarNode scalar when scalar.Style == ScalarStyle.Plain && scalar.Tag.IsEmpty:
                var value = scalar.Value ?? "";
                if (value is "null" or "true" or "false" || JsonNumber().IsMatch(value))
                    writer.WriteRawValue(value);
                else
                    writer.WriteStringValue(ContentYaml.ReadString(scalar, "content"));
                break;
            default:
                writer.WriteStringValue(ContentYaml.ReadString(node, "content"));
                break;
        }
    }

    internal static string WriteBody(JsonElement body, bool escapeMarkup)
    {
        var builder = new StringBuilder();
        Append(body);
        return builder.ToString();

        void Append(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    builder.Append('{');
                    var firstProperty = true;
                    foreach (var property in value.EnumerateObject())
                    {
                        if (!firstProperty) builder.Append(", ");
                        firstProperty = false;
                        builder.Append(ContentYamlWriter.Quote(property.Name, escapeMarkup)).Append(": ");
                        Append(property.Value);
                    }
                    builder.Append('}');
                    break;
                case JsonValueKind.Array:
                    builder.Append('[');
                    var firstItem = true;
                    foreach (var item in value.EnumerateArray())
                    {
                        if (!firstItem) builder.Append(", ");
                        firstItem = false;
                        Append(item);
                    }
                    builder.Append(']');
                    break;
                case JsonValueKind.String:
                    builder.Append(ContentYamlWriter.Quote(value.GetString()!, escapeMarkup));
                    break;
                default:
                    builder.Append(value.GetRawText());
                    break;
            }
        }
    }

    internal static void Validate(KnowledgeContent content)
    {
        RequireVersion(content.SchemaVersion);
        if (content.Kind != KnowledgeContent.KnowledgeKind)
            throw new InvalidDataException($"Expected kind '{KnowledgeContent.KnowledgeKind}'.");
        var source = content.Source ?? throw new InvalidDataException("Expected Knowledge 'source'.");
        if (source.PageId is { } id && (!Guid.TryParseExact(id, "D", out var guid) || guid == Guid.Empty))
            throw new InvalidDataException("Expected a GUID for 'source.pageId'.");
        if (source.Revision is <= 0)
            throw new InvalidDataException("Expected a positive 'source.revision'.");

        var fields = content.Fields ?? throw new InvalidDataException("Expected Knowledge 'fields'.");
        if (fields.Title is null || fields.Slug is null || fields.Tags is null || fields.Tags.Any(tag => tag is null))
            throw new InvalidDataException("Expected title, slug and an array of string tags.");
        if (fields.Content.ValueKind != JsonValueKind.Object
            || !fields.Content.TryGetProperty("type", out var type)
            || type.ValueKind != JsonValueKind.String || type.GetString() != "doc")
            throw new InvalidDataException("Knowledge content must be a TipTap document object.");
        if (Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(fields.Content)) > MaximumContentBytes)
            throw new InvalidDataException("Knowledge content must not exceed 1 MB.");
    }

    internal static bool Equivalent(KnowledgeContent left, KnowledgeContent right) =>
        left.Source == right.Source && left.Fields.Title == right.Fields.Title && left.Fields.Slug == right.Fields.Slug
        && left.Fields.Tags.SequenceEqual(right.Fields.Tags)
        && JsonElement.DeepEquals(left.Fields.Content, right.Fields.Content);

    [GeneratedRegex(@"\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex JsonNumber();
}
