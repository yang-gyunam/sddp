using System.Text;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Models.Specs;
using Sddp.Infrastructure.Services.Content;

namespace Sddp.Infrastructure.Services.Specs;

/// <summary>
/// Spec content Markdown, schemaVersion 1. People read the headings and the table; SDDP reads only
/// the front matter and the marked sections, so every exact-grade string survives Write → Read.
/// </summary>
public static class SpecMarkdown
{
    private static readonly string[] StringFields =
    [
        "description", "decision", "context", "scope", "outOfScope", "definitions", "acceptanceCriteria",
        "reviewTrigger", "requirementId", "bornFromConversationId",
    ];

    private static readonly HashSet<string> Keys = new(StringFields.Concat(["acceptanceConditions", "owners"]), StringComparer.Ordinal);

    /// <summary>Read an exported spec Markdown file. Diagnostics report ignored edits outside the sections.</summary>
    public static SpecContent Read(string markdown, out int inputSchemaVersion, out IReadOnlyList<string> diagnostics)
    {
        var document = ContentMarkdown.Read(markdown);
        var content = ReadContent(document, out inputSchemaVersion);
        diagnostics = ContentMarkdown.IgnoredChanges(document, ContentMarkdown.Read(Emit(content)));
        return content;
    }

    /// <summary>Write the current schema version and verify that the file reads back unchanged and without diagnostics.</summary>
    public static string Write(SpecContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.SchemaVersion != SpecContent.CurrentSchemaVersion || content.Kind != SpecContent.SpecKind)
            throw new InvalidDataException(
                $"{ContentYaml.UnsupportedSchema}: expected {SpecContent.SpecKind} schemaVersion {SpecContent.CurrentSchemaVersion}.");
        content = content.Normalize();
        SpecYaml.Validate(content);
        var text = Emit(content);
        var back = Read(text, out _, out var diagnostics);
        if (!SpecYaml.Equivalent(content, back) || diagnostics.Count > 0)
            throw new InvalidOperationException("Spec Markdown encoder produced text that does not read back as the same content.");
        return text;
    }

    private static SpecContent ReadContent(ContentMarkdownDocument document, out int inputSchemaVersion)
    {
        var front = StrictMap.From(ContentYaml.ReadDocument(document.FrontMatter), "frontMatter");
        var sddp = front.Map("sddp");
        inputSchemaVersion = sddp.Int("schemaVersion");
        if (inputSchemaVersion != SpecContent.CurrentSchemaVersion)
            throw new InvalidDataException(
                $"{ContentYaml.UnsupportedSchema}: {SpecContent.SpecKind} schemaVersion {inputSchemaVersion} is not supported (supported: 1).");
        var kind = sddp.String("kind");
        if (kind != SpecContent.SpecKind)
            throw new InvalidDataException($"Expected kind '{SpecContent.SpecKind}', found '{kind}'.");
        var source = new SpecContentSource(sddp.String("code"), sddp.OptionalString("specId"),
            sddp.OptionalString("version"), sddp.OptionalString("status"));
        sddp.RejectUnknown();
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
        IReadOnlyList<YamlDotNet.RepresentationModel.YamlNode> List(string key)
        {
            var section = document.Section(key);
            if (section.Kind != MarkdownSectionKind.Yaml) throw new InvalidDataException($"Section '{key}' must be a YAML list.");
            return ContentYaml.ReadSequence(ContentYaml.ReadDocument(section.Text), key);
        }

        var fields = new SpecContentFields(
            title, Text("description"), Text("decision"), Text("context"), Text("scope"), Text("outOfScope"),
            Text("definitions"), Text("acceptanceCriteria"),
            List("acceptanceConditions").Select((node, i) => SpecYaml.Condition(node, $"acceptanceConditions[{i}]")).ToArray(),
            List("owners").Select((node, i) => ContentYaml.ReadString(node, $"owners[{i}]")).ToArray(),
            Text("reviewTrigger"), Text("requirementId"), Text("bornFromConversationId"));
        var content = SpecContent.Create(source, fields).Normalize();
        try
        {
            SpecYaml.Validate(content);
        }
        catch (InvalidDataException ex) when (document.CrlfConverted)
        {
            throw new InvalidDataException(
                $"Line endings in the file were converted to CRLF, which changed multi-line values. {ex.Message}", ex);
        }
        return content;
    }

    private static string Emit(SpecContent content)
    {
        var s = content.Source;
        var f = content.Fields;
        var front = new ContentYamlWriter(escapeMarkup: true);
        front.Key(0, "sddp");
        front.String(2, "kind", content.Kind);
        front.Int(2, "schemaVersion", content.SchemaVersion);
        front.String(2, "code", s.Code);
        if (s.SpecId is not null) front.String(2, "specId", s.SpecId);
        if (s.Version is not null) front.String(2, "version", s.Version);
        if (s.Status is not null) front.String(2, "status", s.Status);
        front.String(0, "title", f.Title);

        var md = new ContentMarkdownWriter();
        md.FrontMatter(front.ToString());
        md.Text($"\n# {(f.Title.Trim().Length == 0 ? "Untitled spec" : ContentMarkdown.Display(f.Title))}\n");

        void Group(string title) => md.Text($"\n## {title}\n");
        void Field(string heading, string key, string value)
        {
            md.Text($"\n### {heading}\n\n");
            md.Field(key, value);
        }

        Group("Basic Information");
        Field("Description", "description", f.Description);
        Field("Decision", "decision", f.Decision);
        Group("Scope & Context");
        Field("Context", "context", f.Context);
        Field("Scope", "scope", f.Scope);
        Field("Out of Scope", "outOfScope", f.OutOfScope);
        Group("Criteria & Definitions");
        Field("Definitions", "definitions", f.Definitions);
        Field("Acceptance Criteria", "acceptanceCriteria", f.AcceptanceCriteria);
        md.Text("\n### Acceptance Conditions\n\n" + ConditionTable(f.AcceptanceConditions) + "\n");
        md.Yaml("acceptanceConditions", ConditionYaml(f.AcceptanceConditions));
        Group("Governance");
        md.Text("\n### Owners\n\n");
        md.Yaml("owners", OwnerYaml(f.Owners));
        Field("Review Trigger", "reviewTrigger", f.ReviewTrigger);
        Group("References");
        Field("Source Requirement", "requirementId", f.RequirementId);
        Field("Source Conversation", "bornFromConversationId", f.BornFromConversationId);
        return md.ToString();
    }

    private static string ConditionTable(IReadOnlyList<SpecAcceptanceConditionDto> conditions)
    {
        if (conditions.Count == 0) return "_No acceptance conditions._\n";
        var table = new StringBuilder("| Quote | Declaration | Rule | Expected | Test |\n| --- | --- | --- | --- | --- |\n");
        foreach (var c in conditions)
            table.Append("| ").Append(ContentMarkdown.Display(c.Quote)).Append(" | ").Append(ContentMarkdown.Display(c.DeclarationIdentity))
                .Append(" | ").Append(ContentMarkdown.Display(c.RuleId)).Append(" | ").Append(ContentMarkdown.Display(c.Expected))
                .Append(" | ").Append(c.Test is { } t ? ContentMarkdown.Display(t.Name) : "").Append(" |\n");
        return table.ToString();
    }

    private static string ConditionYaml(IReadOnlyList<SpecAcceptanceConditionDto> conditions)
    {
        if (conditions.Count == 0) return "[]\n";
        var w = new ContentYamlWriter(escapeMarkup: true);
        foreach (var c in conditions)
        {
            w.ItemFirstString(0, "id", c.Id.ToString("D"));
            w.Int(2, "start", c.Start);
            w.String(2, "quote", c.Quote);
            w.String(2, "declarationIdentity", c.DeclarationIdentity);
            w.String(2, "ruleId", c.RuleId);
            w.String(2, "expected", c.Expected);
            if (c.Test is { } test)
            {
                w.Key(2, "test");
                w.String(4, "target", test.Target);
                w.String(4, "name", test.Name);
            }
        }
        return w.ToString();
    }

    private static string OwnerYaml(IReadOnlyList<string> owners)
    {
        if (owners.Count == 0) return "[]\n";
        var w = new ContentYamlWriter(escapeMarkup: true);
        foreach (var owner in owners) w.ItemString(0, owner);
        return w.ToString();
    }
}
