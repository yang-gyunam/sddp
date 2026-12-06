using Sddp.Abstractions.Models.Tasks;
using Sddp.Infrastructure.Services.Content;

namespace Sddp.Infrastructure.Services.Tasks;

/// <summary>Project Task Markdown with strict front matter and marked content sections.</summary>
public static class TaskMarkdown
{
    private static readonly HashSet<string> Keys = new(
        ["title", "description", "priority", "assigneeId", "estimatedHours", "dueDate", "categoryId", "acceptanceCriteria"],
        StringComparer.Ordinal);

    public static TaskContent Read(string markdown, out int inputSchemaVersion, out IReadOnlyList<string> diagnostics)
    {
        var document = ContentMarkdown.Read(markdown);
        var front = StrictMap.From(ContentYaml.ReadDocument(document.FrontMatter), "frontMatter");
        var sddp = front.Map("sddp");
        inputSchemaVersion = sddp.Int("schemaVersion");
        TaskYaml.RequireVersion(inputSchemaVersion);
        var kind = sddp.String("kind");
        if (kind != TaskContent.TaskKind)
            throw new InvalidDataException($"Expected kind '{TaskContent.TaskKind}', found '{kind}'.");
        var source = TaskYaml.ReadSource(sddp);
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

        var criteria = document.Section("acceptanceCriteria");
        if (criteria.Kind != MarkdownSectionKind.Yaml)
            throw new InvalidDataException("Section 'acceptanceCriteria' must be a YAML list.");

        var content = TaskContent.Create(source, new TaskContentFields(
            Text("title"), Text("description"), Text("priority"), Text("assigneeId"),
            Text("estimatedHours"), Text("dueDate"), Text("categoryId"),
            TaskYaml.ReadCriteria(ContentYaml.ReadSequence(ContentYaml.ReadDocument(criteria.Text), criteria.Key))));
        TaskYaml.Validate(content);
        diagnostics = ContentMarkdown.IgnoredChanges(document, ContentMarkdown.Read(Emit(content)));
        return content;
    }

    public static string Write(TaskContent content)
    {
        TaskYaml.Validate(content);
        var markdown = Emit(content);
        var decoded = Read(markdown, out _, out var diagnostics);
        if (!TaskYaml.Equivalent(content, decoded) || diagnostics.Count != 0)
            throw new InvalidOperationException("Task Markdown encoder produced different content on readback.");
        return markdown;
    }

    private static string Emit(TaskContent content)
    {
        var front = new ContentYamlWriter(escapeMarkup: true);
        front.Key(0, "sddp");
        front.String(2, "kind", content.Kind);
        front.Int(2, "schemaVersion", content.SchemaVersion);
        TaskYaml.WriteSource(front, content.Source);

        var fields = content.Fields;
        var markdown = new ContentMarkdownWriter();
        markdown.FrontMatter(front.ToString());
        var title = string.IsNullOrWhiteSpace(fields.Title) ? "Untitled Task" : ContentMarkdown.Display(fields.Title);
        markdown.Text($"\n# {title}\n\n## Overview\n");

        void Field(string heading, string key, string value)
        {
            markdown.Text($"\n### {heading}\n\n");
            markdown.Field(key, value);
        }

        Field("Title", "title", fields.Title);
        Field("Description", "description", fields.Description);
        Field("Priority", "priority", fields.Priority);
        Field("Assignee", "assigneeId", fields.AssigneeId);
        Field("Estimated Hours", "estimatedHours", fields.EstimatedHours);
        Field("Due Date", "dueDate", fields.DueDate);
        Field("Category", "categoryId", fields.CategoryId);
        markdown.Text("\n## Acceptance Criteria\n\n");
        var list = new ContentYamlWriter(escapeMarkup: true);
        foreach (var criterion in fields.AcceptanceCriteria)
            list.ItemString(0, criterion);
        markdown.Yaml("acceptanceCriteria", fields.AcceptanceCriteria.Count == 0 ? "[]" : list.ToString());

        return markdown.ToString();
    }
}
