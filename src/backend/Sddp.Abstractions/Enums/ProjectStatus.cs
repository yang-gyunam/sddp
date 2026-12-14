namespace Sddp.Abstractions.Enums;

/// <summary>
/// Project lifecycle status
/// State transitions: Planning -> Active -> Concluded -> Archived
///                                   Concluded -> Active (Reopen)
/// </summary>
public enum ProjectStatus
{
    /// <summary>Planning phase - assembling members and configuring settings; no content yet</summary>
    Planning = 0,

    /// <summary>Active phase - the only status in which content can be written</summary>
    Active = 1,

    /// <summary>Concluded - read-only, can be reopened</summary>
    Concluded = 2,

    /// <summary>Archived - permanently read-only (terminal)</summary>
    Archived = 3
}

/// <summary>
/// ProjectStatus extension methods
/// </summary>
public static class ProjectStatusExtensions
{
    /// <summary>Can initialize (Planning -> Active)</summary>
    public static bool CanInitialize(this ProjectStatus status)
        => status == ProjectStatus.Planning;

    /// <summary>Can conclude (Active -> Concluded)</summary>
    public static bool CanConclude(this ProjectStatus status)
        => status == ProjectStatus.Active;

    /// <summary>Can reopen (Concluded -> Active)</summary>
    public static bool CanReopen(this ProjectStatus status)
        => status == ProjectStatus.Concluded;

    /// <summary>Can archive (Concluded -> Archived)</summary>
    public static bool CanArchive(this ProjectStatus status)
        => status == ProjectStatus.Concluded;

    /// <summary>Can discard (soft delete) — only a project still in Planning</summary>
    public static bool CanDiscard(this ProjectStatus status)
        => status == ProjectStatus.Planning;

    /// <summary>
    /// Whether a user request of the given kind may write to a project in this status. The table
    /// is the lifecycle contract: content only while Active, settings while Planning or Active,
    /// membership until Archived. Lifecycle transitions check their own rules (CanInitialize and
    /// so on), and requests that change no content are allowed in every status.
    /// </summary>
    public static bool AllowsWrite(this ProjectStatus status, ProjectWriteKind kind) => kind switch
    {
        ProjectWriteKind.Content => status == ProjectStatus.Active,
        ProjectWriteKind.Settings => status is ProjectStatus.Planning or ProjectStatus.Active,
        ProjectWriteKind.Membership => status is not ProjectStatus.Archived,
        ProjectWriteKind.Lifecycle => true,
        ProjectWriteKind.NoContentChange => true,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown project write kind."),
    };

    /// <summary>Read-only status</summary>
    public static bool IsReadOnly(this ProjectStatus status)
        => status is ProjectStatus.Concluded or ProjectStatus.Archived;
}
