namespace Sddp.Abstractions.Enums;

/// <summary>
/// What a user request writes to the project it is scoped to. The project's status decides which
/// kinds it accepts (<see cref="ProjectStatusExtensions.AllowsWrite"/>).
/// </summary>
public enum ProjectWriteKind
{
    /// <summary>
    /// Specs, requirements, conversations, tasks and every other kind of project content. The
    /// default for a write that declares nothing, so a new endpoint is restricted until someone
    /// decides otherwise.
    /// </summary>
    Content = 0,

    /// <summary>The project's own settings: name, description, owner, repository, SLA policies.</summary>
    Settings = 1,

    /// <summary>Adding, deactivating and removing project members, people or AI members.</summary>
    Membership = 2,

    /// <summary>Creating a project and moving it between statuses; each transition checks its own rule.</summary>
    Lifecycle = 3,

    /// <summary>
    /// Requests that store nothing in the project: conversions and previews, search, cancelling
    /// work in progress, personal records such as read marks, and resources outside the project.
    /// </summary>
    NoContentChange = 4,
}
