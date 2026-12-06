namespace Sddp.Abstractions.Models.Tasks;

/// <summary>Project Task content shared by the Form, YAML, and Markdown.</summary>
public sealed record TaskContent(
    int SchemaVersion,
    string Kind,
    TaskContentSource Source,
    TaskContentFields Fields)
{
    public const int CurrentSchemaVersion = 1;
    public const string TaskKind = "sddp.task";

    public static TaskContent Create(TaskContentSource source, TaskContentFields fields) =>
        new(CurrentSchemaVersion, TaskKind, source, fields);
}

/// <summary>Optional identity of the exported Task. Never applied to the target Task.</summary>
public sealed record TaskContentSource(string? TaskId = null, string? UpdatedAt = null);

/// <summary>Editable Task fields. An empty ID or due date denotes an absent value.</summary>
public sealed record TaskContentFields(
    string Title,
    string Description,
    string Priority,
    string AssigneeId,
    string EstimatedHours,
    string DueDate,
    string CategoryId,
    IReadOnlyList<string> AcceptanceCriteria);
