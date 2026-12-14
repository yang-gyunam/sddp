using System.Text.Json.Serialization;
using Sddp.Abstractions.Enums;

namespace Sddp.Abstractions.DTOs;

public record ProjectDto(
    string Id,
    string TenantId,
    string Code,
    string Name,
    string? Description,
    UserRefDto Owner,
    string Status,
    string CreatedAt,
    string UpdatedAt)
{
    /// <summary>Sidebar badges and permissions; only on GET /api/projects?include=summary.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProjectSummaryDto? Summary { get; init; }
}

/// <summary>
/// One project's sidebar badges and the caller's permissions in it. The permissions equal
/// GET /api/projects/{id}/capabilities and are a display hint: mutations are checked again.
/// </summary>
public sealed record ProjectSummaryDto(ProjectBadgesDto Badges, IReadOnlyList<string> Permissions, bool CanWrite);

/// <summary>
/// Sidebar counts: conversations not archived, Draft requirements, InReview specs and InProgress
/// tasks — the second value of each project detail statistic.
/// </summary>
public sealed record ProjectBadgesDto(int Conversations, int Requirements, int Specs, int Tasks)
{
    public static ProjectBadgesDto Empty { get; } = new(0, 0, 0, 0);
}

/// <summary>Projects of the tenant that count toward the project limit, and the limit.</summary>
public sealed record ProjectQuotaDto(int Used, int Limit);

public record ProjectDetailDto(
    string Id,
    string TenantId,
    string Code,
    string Name,
    string? Description,
    UserRefDto Owner,
    string Status,
    string CreatedAt,
    string UpdatedAt,
    ProjectStatisticsDto Statistics,
    IReadOnlyList<ProjectMemberDto> Members);

public record ProjectStatisticsDto(
    StatPairDto Conversations,
    StatPairDto Requirements,
    StatPairDto Specs,
    StatPairDto Artifacts,
    StatPairDto Tasks,
    StatPairDto Glossary,
    StatPairDto Effort);

public record StatPairDto(int Total, int Secondary);

public record ProjectMemberDto(
    string UserId,
    string PersonId,
    string DisplayName,
    string Role,
    string? AvatarUrl,
    string? LastActivityAt,
    bool IsOnline);

public record CreateProjectDto(
    string Code,
    string Name,
    string? Description);

public record UpdateProjectDto(
    string Name,
    string? Description);

public record OwnershipItemDto(
    string EntityType,
    string EntityId,
    string EntityName,
    string? OwnerUserId,
    string? OwnerName);

public record ProjectOwnershipDto(
    IReadOnlyList<OwnershipItemDto> Items);

public record AddProjectMemberDto(
    string UserId,
    string Role);

/// <summary>Current user's capabilities in one tenant/project; server authorization remains authoritative.</summary>
public sealed record ProjectCapabilitiesDto(
    string TenantId, string ProjectId, IReadOnlyList<string> Permissions, bool CanWrite);
