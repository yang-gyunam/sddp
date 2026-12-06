using System.Text.RegularExpressions;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Models.Specs;
using Sddp.Abstractions.ValueObjects;
using Sddp.Domain.Entities;
using Sddp.Infrastructure.Services.Content;
using YamlDotNet.RepresentationModel;

namespace Sddp.Infrastructure.Services.Specs;

/// <summary>
/// Spec content YAML codec, schemaVersion 1.
/// Every exact-grade string survives Write → Read unchanged at the UTF-16 level.
/// </summary>
public static partial class SpecYaml
{
    /// <summary>Read the current schema version.</summary>
    public static SpecContent Read(string yaml) => ReadAny(yaml, out _);

    /// <summary>
    /// Read any supported schema version and promote it to the current one. Unknown and newer
    /// versions are rejected with <c>UNSUPPORTED_SCHEMA</c>; unknown fields are never dropped.
    /// </summary>
    public static SpecContent ReadAny(string yaml, out int inputSchemaVersion)
    {
        var (version, root) = ContentYaml.ReadEnvelope(yaml, SpecContent.SpecKind, SpecContent.CurrentSchemaVersion);
        inputSchemaVersion = version;
        var content = ReadV1(root);
        Validate(content);
        return content;
    }

    /// <summary>Write the current schema version and verify that the text reads back as the same content.</summary>
    public static string Write(SpecContent content) => Write(content, escapeBackticks: false);

    /// <summary>Write the same YAML with backticks escaped for a chat Markdown code block.</summary>
    public static string WriteForMarkdownFence(SpecContent content) => Write(content, escapeBackticks: true);

    private static string Write(SpecContent content, bool escapeBackticks)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.SchemaVersion != SpecContent.CurrentSchemaVersion || content.Kind != SpecContent.SpecKind)
            throw new InvalidDataException(
                $"{ContentYaml.UnsupportedSchema}: expected {SpecContent.SpecKind} schemaVersion {SpecContent.CurrentSchemaVersion}.");
        content = content.Normalize();
        Validate(content);
        var text = Emit(content, escapeBackticks);
        if (!Equivalent(content, Read(text)))
            throw new InvalidOperationException("Spec YAML encoder produced text that does not read back as the same content.");
        return text;
    }

    /// <summary>Content equality at the UTF-16 level for every field.</summary>
    public static bool Equivalent(SpecContent left, SpecContent right) =>
        left.SchemaVersion == right.SchemaVersion && left.Kind == right.Kind && left.Source == right.Source
        && Same(left.Fields, right.Fields);

    private static bool Same(SpecContentFields a, SpecContentFields b) =>
        a.Title == b.Title && a.Description == b.Description && a.Decision == b.Decision && a.Context == b.Context
        && a.Scope == b.Scope && a.OutOfScope == b.OutOfScope && a.Definitions == b.Definitions
        && a.AcceptanceCriteria == b.AcceptanceCriteria && a.AcceptanceConditions.SequenceEqual(b.AcceptanceConditions)
        && a.Owners.SequenceEqual(b.Owners, StringComparer.Ordinal) && a.ReviewTrigger == b.ReviewTrigger
        && a.RequirementId == b.RequirementId && a.BornFromConversationId == b.BornFromConversationId;

    private static SpecContent ReadV1(StrictMap root)
    {
        var sourceMap = root.Map("source");
        var fieldsMap = root.Map("fields");
        root.RejectUnknown();

        var source = new SpecContentSource(
            sourceMap.String("code"),
            sourceMap.OptionalString("specId"),
            sourceMap.OptionalString("version"),
            sourceMap.OptionalString("status"));
        sourceMap.RejectUnknown();

        var fields = new SpecContentFields(
            fieldsMap.String("title"),
            fieldsMap.String("description"),
            fieldsMap.String("decision"),
            fieldsMap.String("context"),
            fieldsMap.String("scope"),
            fieldsMap.String("outOfScope"),
            fieldsMap.String("definitions"),
            fieldsMap.String("acceptanceCriteria"),
            fieldsMap.Sequence("acceptanceConditions").Select((node, i) => Condition(node, $"fields.acceptanceConditions[{i}]")).ToArray(),
            fieldsMap.Sequence("owners").Select((node, i) => ContentYaml.ReadString(node, $"fields.owners[{i}]")).ToArray(),
            fieldsMap.String("reviewTrigger"),
            fieldsMap.String("requirementId"),
            fieldsMap.String("bornFromConversationId"));
        fieldsMap.RejectUnknown();

        // Owners are the one normalized field (SpecOwners rules); all other strings stay exact.
        return SpecContent.Create(source, fields).Normalize();
    }

    internal static SpecAcceptanceConditionDto Condition(YamlNode node, string name)
    {
        var map = StrictMap.From(node, name);
        var id = map.String("id");
        if (!Guid.TryParseExact(id, "D", out var guid))
            throw new InvalidDataException($"Expected a GUID for '{map.Path("id")}'.");
        var start = map.Int("start");
        var quote = map.String("quote");
        var declaration = map.String("declarationIdentity");
        var rule = map.String("ruleId");
        var expected = map.String("expected");
        SpecAcceptanceTestDto? test = null;
        if (map.OptionalMap("test") is { } testMap)
        {
            test = new SpecAcceptanceTestDto(testMap.String("target"), testMap.String("name"));
            testMap.RejectUnknown();
        }
        map.RejectUnknown();
        return new SpecAcceptanceConditionDto(guid, start, quote, declaration, rule, expected, test);
    }

    internal static void Validate(SpecContent content)
    {
        var source = content.Source;
        if (source.SpecId is { } specId && !Guid.TryParseExact(specId, "D", out _))
            throw new InvalidDataException("Expected a GUID for 'source.specId'.");
        if (source.Version is { } version && !SemVer().IsMatch(version))
            throw new InvalidDataException("Expected 'source.version' in major.minor.patch form.");
        if (source.Status is { } status && !Enum.GetNames<SpecStatus>().Contains(status, StringComparer.Ordinal))
            throw new InvalidDataException($"Unknown 'source.status' '{status}'.");

        var fields = content.Fields;
        foreach (var (name, value) in new[] { ("requirementId", fields.RequirementId), ("bornFromConversationId", fields.BornFromConversationId) })
            if (value.Length > 0 && !GlobalUniqueId.TryParse(value, out _))
                throw new InvalidDataException($"Expected an id or \"\" for 'fields.{name}'.");

        try
        {
            SpecAcceptanceConditions.Write(fields.AcceptanceCriteria, fields.AcceptanceConditions);
        }
        catch (SddpException ex)
        {
            throw new InvalidDataException($"fields.acceptanceConditions: {ex.Message}", ex);
        }
    }

    private static string Emit(SpecContent content, bool escapeBackticks)
    {
        var w = new ContentYamlWriter(escapeBackticks: escapeBackticks);
        w.Int(0, "schemaVersion", content.SchemaVersion);
        w.String(0, "kind", content.Kind);

        var s = content.Source;
        w.Key(0, "source");
        w.String(2, "code", s.Code);
        if (s.SpecId is not null) w.String(2, "specId", s.SpecId);
        if (s.Version is not null) w.String(2, "version", s.Version);
        if (s.Status is not null) w.String(2, "status", s.Status);

        var f = content.Fields;
        w.Key(0, "fields");
        w.String(2, "title", f.Title);
        w.String(2, "description", f.Description);
        w.String(2, "decision", f.Decision);
        w.String(2, "context", f.Context);
        w.String(2, "scope", f.Scope);
        w.String(2, "outOfScope", f.OutOfScope);
        w.String(2, "definitions", f.Definitions);
        w.String(2, "acceptanceCriteria", f.AcceptanceCriteria);
        if (f.AcceptanceConditions.Count == 0) w.EmptyList(2, "acceptanceConditions");
        else
        {
            w.Key(2, "acceptanceConditions");
            foreach (var c in f.AcceptanceConditions)
            {
                w.ItemFirstString(4, "id", c.Id.ToString("D"));
                w.Int(6, "start", c.Start);
                w.String(6, "quote", c.Quote);
                w.String(6, "declarationIdentity", c.DeclarationIdentity);
                w.String(6, "ruleId", c.RuleId);
                w.String(6, "expected", c.Expected);
                if (c.Test is { } test)
                {
                    w.Key(6, "test");
                    w.String(8, "target", test.Target);
                    w.String(8, "name", test.Name);
                }
            }
        }
        if (f.Owners.Count == 0) w.EmptyList(2, "owners");
        else
        {
            w.Key(2, "owners");
            foreach (var owner in f.Owners) w.ItemString(4, owner);
        }
        w.String(2, "reviewTrigger", f.ReviewTrigger);
        w.String(2, "requirementId", f.RequirementId);
        w.String(2, "bornFromConversationId", f.BornFromConversationId);
        return w.ToString();
    }

    [GeneratedRegex(@"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex SemVer();
}
