using Microsoft.EntityFrameworkCore;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Infrastructure.Persistence.Contexts;

namespace Sddp.Infrastructure.Services;

/// <summary>
/// Counts sidebar badges with one grouped query per badge, whatever the number of projects.
/// The filters match the second value of each project detail statistic (GetProjectByIdQuery).
/// Project ids are compared as Guid: Npgsql cannot map a list of GlobalUniqueId to an array parameter.
/// </summary>
public sealed class ProjectBadgeCounts(SddpDbContext db) : IProjectBadgeCounts
{
    public async Task<IReadOnlyDictionary<GlobalUniqueId, ProjectBadgesDto>> GetAsync(
        GlobalUniqueId tenantId,
        IReadOnlyCollection<GlobalUniqueId> projectIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projectIds);
        var ids = projectIds.Distinct().Select(id => id.ToGuid()).ToList();
        if (ids.Count == 0) return new Dictionary<GlobalUniqueId, ProjectBadgesDto>();

        var conversations = await db.Conversations.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IsActive && !c.IsArchived
                && c.ProjectId.HasValue && ids.Contains((Guid)c.ProjectId.Value))
            .GroupBy(c => c.ProjectId)
            .Select(g => new { Project = g.Key!.Value, Count = g.Count() })
            .ToDictionaryAsync(row => row.Project, row => row.Count, cancellationToken);
        var requirements = await db.Requirements.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.IsActive && r.ValidTo == null
                && r.Status == RequirementStatus.Draft && ids.Contains((Guid)r.ProjectId))
            .GroupBy(r => r.ProjectId)
            .Select(g => new { Project = g.Key, Count = g.Count() })
            .ToDictionaryAsync(row => row.Project, row => row.Count, cancellationToken);
        var specs = await db.Specs.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.IsActive && s.ValidTo == null
                && s.Status == SpecStatus.InReview && ids.Contains((Guid)s.ProjectId))
            .GroupBy(s => s.ProjectId)
            .Select(g => new { Project = g.Key, Count = g.Count() })
            .ToDictionaryAsync(row => row.Project, row => row.Count, cancellationToken);
        var tasks = await db.TaskItems.AsNoTracking()
            .Where(t => t.TenantId == tenantId && t.IsActive && t.Status == TaskItemStatus.InProgress
                && t.ProjectId.HasValue && ids.Contains((Guid)t.ProjectId.Value))
            .GroupBy(t => t.ProjectId)
            .Select(g => new { Project = g.Key!.Value, Count = g.Count() })
            .ToDictionaryAsync(row => row.Project, row => row.Count, cancellationToken);

        var result = new Dictionary<GlobalUniqueId, ProjectBadgesDto>();
        foreach (var project in conversations.Keys.Concat(requirements.Keys).Concat(specs.Keys).Concat(tasks.Keys).Distinct())
        {
            result[project] = new ProjectBadgesDto(
                conversations.GetValueOrDefault(project),
                requirements.GetValueOrDefault(project),
                specs.GetValueOrDefault(project),
                tasks.GetValueOrDefault(project));
        }

        return result;
    }
}
