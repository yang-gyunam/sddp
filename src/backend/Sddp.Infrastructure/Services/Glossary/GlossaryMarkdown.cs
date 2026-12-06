using Sddp.Abstractions.Models.Glossary;
using Sddp.Infrastructure.Services.Content;

namespace Sddp.Infrastructure.Services.Glossary;

/// <summary>Glossary Markdown with strict front matter and marked content sections.</summary>
public static class GlossaryMarkdown
{
    private static readonly HashSet<string> Keys = new(
        ["definition", "category", "synonyms", "abbreviation", "usageExamples", "relatedTermIds",
         "source", "sourceSpecId", "sourceConversationId", "sourceRequirementId", "ownerUserId"],
        StringComparer.Ordinal);

    public static GlossaryContent Read(string markdown, out int inputSchemaVersion, out IReadOnlyList<string> diagnostics)
    {
        var document = ContentMarkdown.Read(markdown);
        var content = ReadContent(document, out inputSchemaVersion);
        diagnostics = ContentMarkdown.IgnoredChanges(document, ContentMarkdown.Read(Emit(content)));
        return content;
    }

    public static string Write(GlossaryContent content)
    {
        content = GlossaryYaml.PrepareWrite(content);
        var markdown = Emit(content);
        var decoded = Read(markdown, out _, out var diagnostics);
        if (!GlossaryYaml.Equivalent(content, decoded) || diagnostics.Count != 0)
            throw new InvalidOperationException("Glossary Markdown encoder produced different content on readback.");
        return markdown;
    }

    private static GlossaryContent ReadContent(ContentMarkdownDocument document, out int inputSchemaVersion)
    {
        var front = StrictMap.From(ContentYaml.ReadDocument(document.FrontMatter), "frontMatter");
        var sddp = front.Map("sddp");
        inputSchemaVersion = sddp.Int("schemaVersion");
        if (inputSchemaVersion != GlossaryContent.CurrentSchemaVersion)
            throw GlossaryYaml.Unsupported(inputSchemaVersion);
        var kind = sddp.String("kind");
        if (kind != GlossaryContent.GlossaryKind)
            throw new InvalidDataException($"Expected kind '{GlossaryContent.GlossaryKind}', found '{kind}'.");
        var source = GlossaryYaml.ReadSource(sddp);
        front.RejectUnknown();

        if (document.Sections.FirstOrDefault(section => !Keys.Contains(section.Key)) is { } unknown)
            throw new InvalidDataException($"Unknown section '{unknown.Key}'.");

        string Text(string key)
        {
            var section = document.Section(key);
            return section.Kind == MarkdownSectionKind.Raw
                ? section.Text
                : ContentYaml.ReadString(ContentYaml.ReadDocument(section.Text), key);
        }

        string[] List(string key)
        {
            var section = document.Section(key);
            if (section.Kind != MarkdownSectionKind.Yaml)
                throw new InvalidDataException($"Section '{key}' must be a YAML list.");
            return GlossaryYaml.ReadStrings(ContentYaml.ReadSequence(ContentYaml.ReadDocument(section.Text), key), key);
        }

        var content = GlossaryContent.Create(source, new GlossaryContentFields(
            Text("definition"), Text("category"), Text("synonyms"), Text("abbreviation"),
            List("usageExamples"), List("relatedTermIds"), Text("source"), Text("sourceSpecId"),
            Text("sourceConversationId"), Text("sourceRequirementId"), Text("ownerUserId")));
        GlossaryYaml.Validate(content);
        return content;
    }

    private static string Emit(GlossaryContent content)
    {
        var front = new ContentYamlWriter(escapeMarkup: true);
        front.Key(0, "sddp");
        front.String(2, "kind", content.Kind);
        front.Int(2, "schemaVersion", content.SchemaVersion);
        GlossaryYaml.WriteSource(front, 2, content.Source);

        var fields = content.Fields;
        var markdown = new ContentMarkdownWriter();
        markdown.FrontMatter(front.ToString());
        var title = string.IsNullOrWhiteSpace(content.Source.Term) ? "Untitled term" : ContentMarkdown.Display(content.Source.Term);
        markdown.Text($"\n# {title}\n\n## Basic Information\n");

        void Field(string title, string key, string value)
        {
            markdown.Text($"\n### {title}\n\n");
            markdown.Field(key, value);
        }

        void List(string title, string key, IReadOnlyList<string> values)
        {
            markdown.Text($"\n## {title}\n\n");
            var list = new ContentYamlWriter(escapeMarkup: true);
            foreach (var value in values)
                list.ItemString(0, value);
            markdown.Yaml(key, values.Count == 0 ? "[]" : list.ToString());
        }

        Field("Definition", "definition", fields.Definition);
        Field("Category", "category", fields.Category);
        Field("Synonyms", "synonyms", fields.Synonyms);
        Field("Abbreviation", "abbreviation", fields.Abbreviation);
        List("Usage Examples", "usageExamples", fields.UsageExamples);
        List("Related Terms", "relatedTermIds", fields.RelatedTermIds);
        markdown.Text("\n## Sources\n");
        Field("Source", "source", fields.Source);
        Field("Source Specification", "sourceSpecId", fields.SourceSpecId);
        Field("Source Conversation", "sourceConversationId", fields.SourceConversationId);
        Field("Source Requirement", "sourceRequirementId", fields.SourceRequirementId);
        Field("Owner", "ownerUserId", fields.OwnerUserId);
        return markdown.ToString();
    }
}
