using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sddp.Abstractions.Models.Knowledge;
using Sddp.Infrastructure.Services.Content;

namespace Sddp.Infrastructure.Services.Knowledge;

/// <summary>A readable Knowledge page with the structured TipTap document in a marked YAML section.</summary>
public static partial class KnowledgeMarkdown
{
    public static KnowledgeContent Read(string text, out int inputSchemaVersion, out IReadOnlyList<string> diagnostics)
    {
        var document = ContentMarkdown.Read(text);
        var front = StrictMap.From(ContentYaml.ReadDocument(document.FrontMatter), "frontMatter");
        var header = front.Map("sddp");
        inputSchemaVersion = header.Int("schemaVersion");
        KnowledgeYaml.RequireVersion(inputSchemaVersion);
        if (header.String("kind") != KnowledgeContent.KnowledgeKind)
            throw new InvalidDataException($"Expected kind '{KnowledgeContent.KnowledgeKind}'.");
        var source = KnowledgeYaml.ReadSource(header);
        front.RejectUnknown();
        if (document.Sections.FirstOrDefault(section => section.Key is not ("title" or "slug" or "tags" or "content")) is { } unknown)
            throw new InvalidDataException($"Unknown section '{unknown.Key}'.");

        var tagMap = StrictMap.From(ContentYaml.ReadDocument(ReadYaml("tags")), "tags section");
        var tags = KnowledgeYaml.ReadTags(tagMap.Take("tags"));
        tagMap.RejectUnknown();
        var content = KnowledgeContent.Create(source, new(
            ReadText("title"), ReadText("slug"), tags, KnowledgeYaml.ReadBodySection(ReadYaml("content"))));
        KnowledgeYaml.Validate(content);
        diagnostics = ContentMarkdown.IgnoredChanges(document, ContentMarkdown.Read(Emit(content)));
        return content;

        string ReadText(string key)
        {
            var section = document.Section(key);
            return section.Kind == MarkdownSectionKind.Raw
                ? section.Text
                : ContentYaml.ReadString(ContentYaml.ReadDocument(section.Text), key);
        }

        string ReadYaml(string key)
        {
            var section = document.Section(key);
            return section.Kind == MarkdownSectionKind.Yaml
                ? section.Text
                : throw new InvalidDataException($"Section '{key}' must be YAML.");
        }
    }

    public static string Write(KnowledgeContent content)
    {
        KnowledgeYaml.Validate(content);
        var markdown = Emit(content);
        ContentYaml.DecodeInput(markdown, null);
        if (!KnowledgeYaml.Equivalent(content, Read(markdown, out _, out var diagnostics)) || diagnostics.Count != 0)
            throw new InvalidDataException("Knowledge Markdown cannot represent the supplied content exactly.");
        return markdown;
    }

    private static string Emit(KnowledgeContent content)
    {
        var front = new ContentYamlWriter(escapeMarkup: true);
        front.Key(0, "sddp");
        front.String(2, "kind", content.Kind);
        front.Int(2, "schemaVersion", content.SchemaVersion);
        KnowledgeYaml.WriteSource(front, content.Source);

        var fields = content.Fields;
        var tags = new ContentYamlWriter(escapeMarkup: true);
        KnowledgeYaml.WriteTags(tags, 0, "tags", fields.Tags);

        var writer = new ContentMarkdownWriter();
        writer.FrontMatter(front.ToString());
        writer.Text($"\n# {(string.IsNullOrWhiteSpace(fields.Title) ? "Untitled Knowledge Page" : Inline(fields.Title))}\n\n## Title\n\n");
        writer.Field("title", fields.Title);
        writer.Text("\n## Slug\n\n");
        writer.Field("slug", fields.Slug);
        writer.Text("\n## Tags\n\n");
        writer.Yaml("tags", tags.ToString());
        writer.Text("\n## Page\n\n");
        var prefix = writer.ToString();
        // An HTML comment hides only its marker. Fencing the data keeps the structured copy readable as YAML.
        var appendix = new ContentMarkdownWriter();
        appendix.Text("\n\n```yaml\n");
        appendix.Yaml("content", KnowledgeYaml.WriteBody(fields.Content, escapeMarkup: true));
        appendix.Text("```\n");
        var suffix = appendix.ToString();
        var bytesAvailable = ContentYaml.MaxBytes - Encoding.UTF8.GetByteCount(prefix) - Encoding.UTF8.GetByteCount(suffix);
        return prefix + FitDisplay(Readable(fields.Content), bytesAvailable) + suffix;
    }

    private static string FitDisplay(string value, int byteLimit)
    {
        if (Encoding.UTF8.GetByteCount(value) <= byteLimit) return value;
        const string note = "\n\nThe full body is in the structured section below.";
        var remaining = byteLimit - note.Length;
        if (remaining < 0) return "";

        var length = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if ((remaining -= rune.Utf8SequenceLength) < 0) break;
            length += rune.Utf16SequenceLength;
        }
        return value[..length] + note;
    }

    private static string Readable(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object
            || !node.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
            return "";
        var children = node.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array
            ? content.EnumerateArray().Select(Readable).ToArray()
            : [];
        var line = string.Concat(children);
        return type.GetString() switch
        {
            "text" when node.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String =>
                Inline(text.GetString()!),
            "heading" => new string('#', GetNumber(node, "level", 1, 3) + 2) + " " + line,
            "bulletList" => string.Join('\n', children.Select(item => "- " + IndentContinuation(item, "  "))),
            "orderedList" => string.Join('\n', children.Select((item, i) =>
                ((long)GetNumber(node, "start", 1, int.MaxValue) + i).ToString(CultureInfo.InvariantCulture)
                    + ". " + IndentContinuation(item, "   "))),
            "listItem" or "doc" or "tableCell" or "tableHeader" => string.Join("\n\n", children),
            "blockquote" => "> " + IndentContinuation(string.Join("\n\n", children), "> "),
            "table" => string.Join("\n\n", children),
            "tableRow" => string.Join(" | ", children),
            "hardBreak" => "\n",
            "horizontalRule" => "---",
            "sddpEntityMention" => Mention(node),
            _ => line,
        };
    }

    private static string Inline(string value) =>
        MarkdownPunctuation().Replace(ContentMarkdown.Display(value).Replace("\\|", "|", StringComparison.Ordinal), @"\$0");

    private static string IndentContinuation(string value, string prefix) =>
        value.Replace("\n", "\n" + prefix, StringComparison.Ordinal);

    private static int GetNumber(JsonElement node, string key, int minimum, int maximum) =>
        node.TryGetProperty("attrs", out var attrs) && attrs.ValueKind == JsonValueKind.Object
        && attrs.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var number) ? Math.Clamp(number, minimum, maximum) : minimum;

    private static string Mention(JsonElement node)
    {
        if (!node.TryGetProperty("attrs", out var attrs) || attrs.ValueKind != JsonValueKind.Object
            || !attrs.TryGetProperty("entityType", out var type) || type.ValueKind != JsonValueKind.String
            || !attrs.TryGetProperty("entityId", out var id) || id.ValueKind != JsonValueKind.String)
            return "";
        return Inline($"{type.GetString()} {id.GetString()}");
    }

    [GeneratedRegex(@"[\\`*_{}\[\]()#+\-.!|>~]", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownPunctuation();
}
