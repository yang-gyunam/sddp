using System.Text.RegularExpressions;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Models.Requirements;
using Sddp.Abstractions.ValueObjects;
using Sddp.Infrastructure.Services.Content;

namespace Sddp.Infrastructure.Services.Requirements;

/// <summary>
/// Requirement content YAML codec, schemaVersion 1. Shares the strict envelope and the encoder with
/// the spec codec; every exact-grade string survives Write → Read unchanged at the UTF-16 level.
/// </summary>
public static partial class RequirementYaml
{
    /// <summary>Read the current schema version.</summary>
    public static RequirementContent Read(string yaml) => ReadAny(yaml, out _);

    /// <summary>Read any supported schema version and promote it to the current one.</summary>
    public static RequirementContent ReadAny(string yaml, out int inputSchemaVersion)
    {
        var (version, root) = ContentYaml.ReadEnvelope(yaml, RequirementContent.RequirementKind, RequirementContent.CurrentSchemaVersion);
        inputSchemaVersion = version;
        var content = ReadV1(root);
        Validate(content);
        return content;
    }

    /// <summary>Write the current schema version and verify that the text reads back as the same content.</summary>
    public static string Write(RequirementContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        RequireCurrent(content);
        content = content.Normalize();
        Validate(content);
        var text = Emit(content);
        if (!Equivalent(content, Read(text)))
            throw new InvalidOperationException("Requirement YAML encoder produced text that does not read back as the same content.");
        return text;
    }

    /// <summary>Content equality at the UTF-16 level (records compare strings ordinally).</summary>
    public static bool Equivalent(RequirementContent left, RequirementContent right) =>
        left.SchemaVersion == right.SchemaVersion && left.Kind == right.Kind && left.Source == right.Source
        && left.Fields == right.Fields;

    internal static void RequireCurrent(RequirementContent content)
    {
        if (content.SchemaVersion != RequirementContent.CurrentSchemaVersion || content.Kind != RequirementContent.RequirementKind)
            throw new InvalidDataException(
                $"{ContentYaml.UnsupportedSchema}: expected {RequirementContent.RequirementKind} schemaVersion {RequirementContent.CurrentSchemaVersion}.");
    }

    internal static InvalidDataException Unsupported(int version) => new(
        $"{ContentYaml.UnsupportedSchema}: {RequirementContent.RequirementKind} schemaVersion {version} is not supported (supported: 1).");

    internal static RequirementContentSource Source(StrictMap map)
    {
        var source = new RequirementContentSource(
            map.String("code"),
            map.OptionalString("requirementId"),
            map.OptionalString("version"),
            map.OptionalString("status"),
            map.OptionalString("level"));
        map.RejectUnknown();
        return source;
    }

    private static RequirementContent ReadV1(StrictMap root)
    {
        var sourceMap = root.Map("source");
        var fieldsMap = root.Map("fields");
        root.RejectUnknown();
        var source = Source(sourceMap);
        var fields = new RequirementContentFields(
            fieldsMap.String("title"),
            fieldsMap.String("description"),
            fieldsMap.String("priority"),
            fieldsMap.String("ownerUserId"),
            fieldsMap.String("conversationId"),
            fieldsMap.String("parentId"));
        fieldsMap.RejectUnknown();
        return RequirementContent.Create(source, fields);
    }

    internal static void Validate(RequirementContent content)
    {
        var source = content.Source;
        if (source.RequirementId is { } id && !Guid.TryParseExact(id, "D", out _))
            throw new InvalidDataException("Expected a GUID for 'source.requirementId'.");
        if (source.Version is { } version && !SemVer().IsMatch(version))
            throw new InvalidDataException("Expected 'source.version' in major.minor.patch form.");
        RequireName<RequirementStatus>(source.Status, "source.status");
        RequireName<RequirementLevel>(source.Level, "source.level");

        var fields = content.Fields;
        if (!Enum.GetNames<RequirementPriority>().Contains(fields.Priority, StringComparer.Ordinal))
            throw new InvalidDataException(
                $"Expected 'fields.priority' to be one of {string.Join(", ", Enum.GetNames<RequirementPriority>())}.");
        foreach (var (name, value) in new[]
                 {
                     ("ownerUserId", fields.OwnerUserId), ("conversationId", fields.ConversationId), ("parentId", fields.ParentId),
                 })
            if (value.Length > 0 && (!Guid.TryParseExact(value, "D", out var referenceId) || referenceId == Guid.Empty))
                throw new InvalidDataException($"Expected an id or \"\" for 'fields.{name}'.");
    }

    private static void RequireName<TEnum>(string? value, string name) where TEnum : struct, Enum
    {
        if (value is not null && !Enum.GetNames<TEnum>().Contains(value, StringComparer.Ordinal))
            throw new InvalidDataException($"Unknown '{name}' '{value}'.");
    }

    internal static void WriteSource(ContentYamlWriter w, int indent, RequirementContentSource s)
    {
        w.String(indent, "code", s.Code);
        if (s.RequirementId is not null) w.String(indent, "requirementId", s.RequirementId);
        if (s.Version is not null) w.String(indent, "version", s.Version);
        if (s.Status is not null) w.String(indent, "status", s.Status);
        if (s.Level is not null) w.String(indent, "level", s.Level);
    }

    private static string Emit(RequirementContent content)
    {
        var w = new ContentYamlWriter();
        w.Int(0, "schemaVersion", content.SchemaVersion);
        w.String(0, "kind", content.Kind);
        w.Key(0, "source");
        WriteSource(w, 2, content.Source);
        var f = content.Fields;
        w.Key(0, "fields");
        w.String(2, "title", f.Title);
        w.String(2, "description", f.Description);
        w.String(2, "priority", f.Priority);
        w.String(2, "ownerUserId", f.OwnerUserId);
        w.String(2, "conversationId", f.ConversationId);
        w.String(2, "parentId", f.ParentId);
        return w.ToString();
    }

    [GeneratedRegex(@"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex SemVer();
}
