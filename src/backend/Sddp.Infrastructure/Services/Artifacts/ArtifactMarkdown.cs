using Sddp.Abstractions.Models.Artifacts;
using Sddp.Infrastructure.Services.Content;

namespace Sddp.Infrastructure.Services.Artifacts;

/// <summary>Artifact tracking Markdown with strict front matter and marked fields.</summary>
public static class ArtifactMarkdown
{
    private static readonly HashSet<string> Keys = new(
        ["artifactPath", "artifactType", "entityName", "specId", "glossaryTermId", "sourceConversationId", "sourceRequirementId", "ownerUserId"],
        StringComparer.Ordinal);

    public static ArtifactContent Read(string markdown, out int inputSchemaVersion, out IReadOnlyList<string> diagnostics)
    {
        var document = ContentMarkdown.Read(markdown);
        var front = StrictMap.From(ContentYaml.ReadDocument(document.FrontMatter), "frontMatter");
        var sddp = front.Map("sddp");
        inputSchemaVersion = sddp.Int("schemaVersion");
        ArtifactYaml.RequireVersion(inputSchemaVersion);
        var kind = sddp.String("kind");
        if (kind != ArtifactContent.ArtifactKind)
            throw new InvalidDataException($"Expected kind '{ArtifactContent.ArtifactKind}', found '{kind}'.");
        var source = ArtifactYaml.ReadSource(sddp);
        front.RejectUnknown();

        if (document.Sections.FirstOrDefault(section => !Keys.Contains(section.Key)) is { } unknown)
            throw new InvalidDataException($"Unknown section '{unknown.Key}'.");

        var content = ArtifactContent.Create(source, ArtifactYaml.ReadFields(ReadText));
        ArtifactYaml.Validate(content);
        diagnostics = ContentMarkdown.IgnoredChanges(document, ContentMarkdown.Read(Emit(content)));
        return content;

        string ReadText(string key)
        {
            var section = document.Section(key);
            return section.Kind == MarkdownSectionKind.Raw
                ? section.Text
                : ContentYaml.ReadString(ContentYaml.ReadDocument(section.Text), key);
        }
    }

    public static string Write(ArtifactContent content)
    {
        ArtifactYaml.Validate(content);
        var markdown = Emit(content);
        var decoded = Read(markdown, out _, out var diagnostics);
        if (content != decoded || diagnostics.Count != 0)
            throw new InvalidOperationException("Artifact Markdown encoder produced different content on readback.");
        return markdown;
    }

    private static string Emit(ArtifactContent content)
    {
        var front = new ContentYamlWriter(escapeMarkup: true);
        front.Key(0, "sddp");
        front.String(2, "kind", content.Kind);
        front.Int(2, "schemaVersion", content.SchemaVersion);
        ArtifactYaml.WriteSource(front, content.Source);

        var fields = content.Fields;
        var markdown = new ContentMarkdownWriter();
        markdown.FrontMatter(front.ToString());
        var title = string.IsNullOrWhiteSpace(fields.EntityName) ? fields.ArtifactPath : fields.EntityName;
        markdown.Text($"\n# {(string.IsNullOrWhiteSpace(title) ? "Untitled Artifact" : ContentMarkdown.Display(title))}\n\n## Tracking\n");

        Field("Artifact Path", "artifactPath", fields.ArtifactPath);
        Field("Artifact Type", "artifactType", fields.ArtifactType);
        Field("Entity Name", "entityName", fields.EntityName);
        markdown.Text("\n## References\n");
        Field("Specification", "specId", fields.SpecId);
        Field("Glossary Term", "glossaryTermId", fields.GlossaryTermId);
        Field("Source Conversation", "sourceConversationId", fields.SourceConversationId);
        Field("Source Requirement", "sourceRequirementId", fields.SourceRequirementId);
        Field("Owner", "ownerUserId", fields.OwnerUserId);
        return markdown.ToString();

        void Field(string heading, string key, string value)
        {
            markdown.Text($"\n### {heading}\n\n");
            markdown.Field(key, value);
        }
    }
}
