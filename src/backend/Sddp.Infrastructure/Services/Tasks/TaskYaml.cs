using System.Globalization;
using System.Text.RegularExpressions;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Models.Tasks;
using Sddp.Infrastructure.Services.Content;
using YamlDotNet.RepresentationModel;

namespace Sddp.Infrastructure.Services.Tasks;

/// <summary>Strict project Task YAML codec for schema version 1.</summary>
public static partial class TaskYaml
{
    public static TaskContent Read(string yaml) => ReadAny(yaml, out _);

    public static TaskContent ReadAny(string yaml, out int inputSchemaVersion)
    {
        var (version, root) = ContentYaml.ReadEnvelope(yaml, TaskContent.TaskKind, TaskContent.CurrentSchemaVersion);
        inputSchemaVersion = version;
        var source = ReadSource(root.Map("source"));
        var map = root.Map("fields");
        var fields = new TaskContentFields(
            map.String("title"), map.String("description"), map.String("priority"), map.String("assigneeId"),
            map.String("estimatedHours"), map.String("dueDate"), map.String("categoryId"),
            ReadCriteria(map.Sequence("acceptanceCriteria")));
        map.RejectUnknown();
        root.RejectUnknown();
        var content = TaskContent.Create(source, fields);
        Validate(content);
        return content;
    }

    public static string Write(TaskContent content)
    {
        Validate(content);
        var header = new ContentYamlWriter();
        header.Int(0, "schemaVersion", content.SchemaVersion);
        header.String(0, "kind", content.Kind);
        var hasSource = content.Source.TaskId is not null || content.Source.UpdatedAt is not null;
        if (hasSource)
        {
            header.Key(0, "source");
            WriteSource(header, content.Source);
        }

        var fields = content.Fields;
        var writer = new ContentYamlWriter();
        writer.Key(0, "fields");
        writer.String(2, "title", fields.Title);
        writer.String(2, "description", fields.Description);
        writer.String(2, "priority", fields.Priority);
        writer.String(2, "assigneeId", fields.AssigneeId);
        writer.String(2, "estimatedHours", fields.EstimatedHours);
        writer.String(2, "dueDate", fields.DueDate);
        writer.String(2, "categoryId", fields.CategoryId);
        if (fields.AcceptanceCriteria.Count == 0)
            writer.EmptyList(2, "acceptanceCriteria");
        else
        {
            writer.Key(2, "acceptanceCriteria");
            foreach (var criterion in fields.AcceptanceCriteria)
                writer.ItemString(4, criterion);
        }

        var yaml = header.ToString() + (hasSource ? "" : "source: {}\n") + writer.ToString();
        if (!Equivalent(content, Read(yaml)))
            throw new InvalidOperationException("Task YAML encoder produced different content on readback.");
        return yaml;
    }

    public static bool Equivalent(TaskContent left, TaskContent right) =>
        left.SchemaVersion == right.SchemaVersion && left.Kind == right.Kind && left.Source == right.Source
        && (left.Fields with { AcceptanceCriteria = right.Fields.AcceptanceCriteria }) == right.Fields
        && left.Fields.AcceptanceCriteria.SequenceEqual(right.Fields.AcceptanceCriteria, StringComparer.Ordinal);

    internal static void RequireVersion(int version)
    {
        if (version != TaskContent.CurrentSchemaVersion)
            throw new InvalidDataException($"{ContentYaml.UnsupportedSchema}: {TaskContent.TaskKind} schemaVersion {version} is not supported (supported: 1).");
    }

    internal static TaskContentSource ReadSource(StrictMap map)
    {
        var source = new TaskContentSource(map.OptionalString("taskId"), map.OptionalString("updatedAt"));
        map.RejectUnknown();
        return source;
    }

    internal static void WriteSource(ContentYamlWriter writer, TaskContentSource source)
    {
        if (source.TaskId is { } id) writer.String(2, "taskId", id);
        if (source.UpdatedAt is { } updatedAt) writer.String(2, "updatedAt", updatedAt);
    }

    internal static string[] ReadCriteria(IReadOnlyList<YamlNode> nodes) => nodes
        .Select((node, i) => ContentYaml.ReadString(node, $"fields.acceptanceCriteria[{i}]")).ToArray();

    internal static void Validate(TaskContent content)
    {
        if (content.Kind != TaskContent.TaskKind)
            throw new InvalidDataException($"Expected kind '{TaskContent.TaskKind}', found '{content.Kind}'.");
        RequireVersion(content.SchemaVersion);

        var source = content.Source ?? throw new InvalidDataException("Expected 'source' metadata.");
        if (source.TaskId is { } id) RequireId(id, "source.taskId");
        if (source.UpdatedAt is { } updatedAt && (!TimestampText().IsMatch(updatedAt)
            || !DateTimeOffset.TryParse(updatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
            throw new InvalidDataException("Expected an ISO 8601 timestamp with an offset for 'source.updatedAt'.");

        var fields = content.Fields ?? throw new InvalidDataException("Expected Task 'fields'.");
        if (fields.Title is null) throw new InvalidDataException("Expected a string for 'fields.title'.");
        if (fields.Description is null) throw new InvalidDataException("Expected a string for 'fields.description'.");
        if (!Enum.GetNames<TaskItemPriority>().Contains(fields.Priority, StringComparer.Ordinal))
            throw new InvalidDataException($"Unknown 'fields.priority' '{fields.Priority}'.");
        if (fields.AssigneeId != "") RequireId(fields.AssigneeId, "fields.assigneeId");
        if (fields.CategoryId != "") RequireId(fields.CategoryId, "fields.categoryId");
        if (fields.EstimatedHours is null || !HoursText().IsMatch(fields.EstimatedHours))
            throw new InvalidDataException("Expected a non-negative decimal string for 'fields.estimatedHours' (up to 8 whole digits and 2 fractional digits).");
        if (fields.DueDate != "" && !DateOnly.TryParseExact(fields.DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new InvalidDataException("Expected 'fields.dueDate' in yyyy-MM-dd form or an empty string.");
        if (fields.AcceptanceCriteria is null || fields.AcceptanceCriteria.Any(criterion => criterion is null))
            throw new InvalidDataException("Expected a list of strings for 'fields.acceptanceCriteria'.");
    }

    private static void RequireId(string? value, string key)
    {
        if (!Guid.TryParseExact(value, "D", out var id) || id == Guid.Empty)
            throw new InvalidDataException($"Expected a GUID for '{key}'.");
    }

    [GeneratedRegex(@"\A(?:0|[1-9][0-9]{0,7})(?:\.[0-9]{1,2})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex HoursText();

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimestampText();
}
