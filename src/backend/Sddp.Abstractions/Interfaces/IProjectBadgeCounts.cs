using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.ValueObjects;

namespace Sddp.Abstractions.Interfaces;

/// <summary>
/// Sidebar badge counts for many projects, computed by the database.
///
/// The sidebar used to read every project's detail statistics, which load all specs, requirements,
/// conversations, artifacts, tasks, glossary terms and worklogs of the project to count them. That made
/// each app start grow with the number of projects and their history.
/// </summary>
public interface IProjectBadgeCounts
{
    /// <summary>
    /// Counts for <paramref name="projectIds"/> in <paramref name="tenantId"/> with one grouped query per
    /// badge. Projects without any counted row are absent; callers treat them as <see cref="ProjectBadgesDto.Empty"/>.
    /// </summary>
    Task<IReadOnlyDictionary<GlobalUniqueId, ProjectBadgesDto>> GetAsync(
        GlobalUniqueId tenantId,
        IReadOnlyCollection<GlobalUniqueId> projectIds,
        CancellationToken cancellationToken = default);
}
