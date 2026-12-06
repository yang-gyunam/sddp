using Sddp.Abstractions.Models.Requirements;
using Sddp.Infrastructure.Services.Content;

namespace Sddp.Infrastructure.Services.Requirements;

/// <summary>
/// Requirement content Markdown, schemaVersion 1. People read the headings; SDDP reads only the front
/// matter and the marked sections (same marker rules as the spec Markdown).
/// </summary>
public static class RequirementMarkdown
{
    private static readonly HashSet<string> Keys = new(
        ["description", "priority", "ownerUserId", "conversationId", "parentId"], StringComparer.Ordinal);

    /// <summary>Read an exported requirement Markdown file. Diagnostics report ignored edits outside the sections.</summary>
    public static RequirementContent Read(string markdown, out int inputSchemaVersion, out IReadOnlyList<string> diagnostics)
    {
        var document = ContentMarkdown.Read(markdown);
        var content = ReadContent(document, out inputSchemaVersion);
        diagnostics = ContentMarkdown.IgnoredChanges(document, ContentMarkdown.Read(Emit(content)));
        return content;
    }

    /// <summary>Write the current schema version and verify that the file reads back unchanged and without diagnostics.</summary>
    public static string Write(RequirementContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        RequirementYaml.RequireCurrent(content);
        content = content.Normalize();
        RequirementYaml.Validate(content);
        var text = Emit(content);
        var back = Read(text, out _, out var diagnostics);
        if (!RequirementYaml.Equivalent(content, back) || diagnostics.Count > 0)
            throw new InvalidOperationException("Requirement Markdown encoder produced text that does not read back as the same content.");
        return text;
    }

    private static RequirementContent ReadContent(ContentMarkdownDocument document, out int inputSchemaVersion)
    {
        var front = StrictMap.From(ContentYaml.ReadDocument(document.FrontMatter), "frontMatter");
        var sddp = front.Map("sddp");
        inputSchemaVersion = sddp.Int("schemaVersion");
        if (inputSchemaVersion != RequirementContent.CurrentSchemaVersion)
            throw RequirementYaml.Unsupported(inputSchemaVersion);
        var kind = sddp.String("kind");
        if (kind != RequirementContent.RequirementKind)
            throw new InvalidDataException($"Expected kind '{RequirementContent.RequirementKind}', found '{kind}'.");
        var source = RequirementYaml.Source(sddp);
        var title = front.String("title");
        front.RejectUnknown();

        if (document.Sections.FirstOrDefault(s => !Keys.Contains(s.Key)) is { } unknown)
            throw new InvalidDataException($"Unknown section '{unknown.Key}'.");
        string Text(string key)
        {
            var section = document.Section(key);
            return section.Kind == MarkdownSectionKind.Raw
                ? section.Text
                : ContentYaml.ReadString(ContentYaml.ReadDocument(section.Text), key);
        }

        var content = RequirementContent.Create(source, new RequirementContentFields(
            title, Text("description"), Text("priority"), Text("ownerUserId"), Text("conversationId"), Text("parentId")));
        RequirementYaml.Validate(content);
        return content;
    }

    private static string Emit(RequirementContent content)
    {
        var f = content.Fields;
        // "sddp" holds kind and schemaVersion first, then the source keys (the YAML source map's order).
        var front = new ContentYamlWriter(escapeMarkup: true);
        front.Key(0, "sddp");
        front.String(2, "kind", content.Kind);
        front.Int(2, "schemaVersion", content.SchemaVersion);
        RequirementYaml.WriteSource(front, 2, content.Source);
        front.String(0, "title", f.Title);

        var md = new ContentMarkdownWriter();
        md.FrontMatter(front.ToString());
        md.Text($"\n# {(f.Title.Trim().Length == 0 ? "Untitled requirement" : ContentMarkdown.Display(f.Title))}\n");

        void Group(string title) => md.Text($"\n## {title}\n");
        void Field(string heading, string key, string value)
        {
            md.Text($"\n### {heading}\n\n");
            md.Field(key, value);
        }

        Group("Basic Information");
        Field("Description", "description", f.Description);
        Field("Priority", "priority", f.Priority);
        Field("Owner", "ownerUserId", f.OwnerUserId);
        Group("References");
        Field("Source Conversation", "conversationId", f.ConversationId);
        Field("Parent Requirement", "parentId", f.ParentId);
        return md.ToString();
    }
}
