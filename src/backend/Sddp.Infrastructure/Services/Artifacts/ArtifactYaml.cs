using System.Globalization;
using System.Text.RegularExpressions;
using Sddp.Abstractions.Models.Artifacts;
using Sddp.Domain.Enums;
using Sddp.Infrastructure.Services.Content;

namespace Sddp.Infrastructure.Services.Artifacts;

/// <summary>Strict YAML codec for artifact tracking metadata schema version 1.</summary>
public static partial class ArtifactYaml
{
    public static ArtifactContent Read(string yaml) => ReadAny(yaml, out _);

    public static ArtifactContent ReadAny(string yaml, out int inputSchemaVersion)
    {
        var (version, root) = ContentYaml.ReadEnvelope(yaml, ArtifactContent.ArtifactKind, ArtifactContent.CurrentSchemaVersion);
        inputSchemaVersion = version;

        var source = ReadSource(root.Map("source"));
        var map = root.Map("fields");
        var fields = ReadFields(map.String);
        map.RejectUnknown();
        root.RejectUnknown();

        var content = ArtifactContent.Create(source, fields);
        Validate(content);
        return content;
    }

    public static string Write(ArtifactContent content)
    {
        Validate(content);
        var header = new ContentYamlWriter();
        header.Int(0, "schemaVersion", content.SchemaVersion);
        header.String(0, "kind", content.Kind);
        var hasSource = content.Source.ArtifactId is not null || content.Source.UpdatedAt is not null;
        if (hasSource)
        {
            header.Key(0, "source");
            WriteSource(header, content.Source);
        }

        var fields = content.Fields;
        var writer = new ContentYamlWriter();
        writer.Key(0, "fields");
        writer.String(2, "artifactPath", fields.ArtifactPath);
        writer.String(2, "artifactType", fields.ArtifactType);
        writer.String(2, "entityName", fields.EntityName);
        writer.String(2, "specId", fields.SpecId);
        writer.String(2, "glossaryTermId", fields.GlossaryTermId);
        writer.String(2, "sourceConversationId", fields.SourceConversationId);
        writer.String(2, "sourceRequirementId", fields.SourceRequirementId);
        writer.String(2, "ownerUserId", fields.OwnerUserId);

        var yaml = header.ToString() + (hasSource ? "" : "source: {}\n") + writer.ToString();
        if (content != Read(yaml))
            throw new InvalidOperationException("Artifact YAML encoder produced different content on readback.");
        return yaml;
    }

    internal static void RequireVersion(int version)
    {
        if (version != ArtifactContent.CurrentSchemaVersion)
            throw new InvalidDataException($"{ContentYaml.UnsupportedSchema}: {ArtifactContent.ArtifactKind} schemaVersion {version} is not supported (supported: 1).");
    }

    internal static ArtifactContentSource ReadSource(StrictMap map)
    {
        var source = new ArtifactContentSource(map.OptionalString("artifactId"), map.OptionalString("updatedAt"));
        map.RejectUnknown();
        return source;
    }

    internal static void WriteSource(ContentYamlWriter writer, ArtifactContentSource source)
    {
        if (source.ArtifactId is { } id) writer.String(2, "artifactId", id);
        if (source.UpdatedAt is { } updatedAt) writer.String(2, "updatedAt", updatedAt);
    }

    internal static ArtifactContentFields ReadFields(Func<string, string> read) => new(
        read("artifactPath"), read("artifactType"), read("entityName"), read("specId"), read("glossaryTermId"),
        read("sourceConversationId"), read("sourceRequirementId"), read("ownerUserId"));

    internal static void Validate(ArtifactContent content)
    {
        if (content.Kind != ArtifactContent.ArtifactKind)
            throw new InvalidDataException($"Expected kind '{ArtifactContent.ArtifactKind}', found '{content.Kind}'.");
        RequireVersion(content.SchemaVersion);

        var source = content.Source ?? throw new InvalidDataException("Expected 'source' metadata.");
        if (source.ArtifactId is { } id) RequireId(id, "source.artifactId");
        if (source.UpdatedAt is { } time && (!TimestampText().IsMatch(time)
            || !DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
            throw new InvalidDataException("Expected an ISO 8601 timestamp with an offset for 'source.updatedAt'.");

        var fields = content.Fields ?? throw new InvalidDataException("Expected artifact 'fields'.");
        if (fields.ArtifactPath is null) throw new InvalidDataException("Expected a string for 'fields.artifactPath'.");
        if (fields.EntityName is null) throw new InvalidDataException("Expected a string for 'fields.entityName'.");
        if (!Enum.TryParse<ArtifactType>(fields.ArtifactType, out var type) || Enum.GetName(type) != fields.ArtifactType)
            throw new InvalidDataException($"Unknown 'fields.artifactType' '{fields.ArtifactType}'.");
        foreach (var (key, value) in new[]
                 {
                     ("specId", fields.SpecId), ("glossaryTermId", fields.GlossaryTermId),
                     ("sourceConversationId", fields.SourceConversationId), ("sourceRequirementId", fields.SourceRequirementId),
                     ("ownerUserId", fields.OwnerUserId),
                 })
        {
            if (value != "") RequireId(value, $"fields.{key}");
        }
    }

    private static void RequireId(string? value, string key)
    {
        if (!Guid.TryParseExact(value, "D", out var id) || id == Guid.Empty)
            throw new InvalidDataException($"Expected a GUID for '{key}'.");
    }

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimestampText();
}
