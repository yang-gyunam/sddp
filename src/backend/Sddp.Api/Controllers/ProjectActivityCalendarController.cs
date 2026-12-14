using System.Globalization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sddp.Abstractions.Constants;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.ValueObjects;
using Sddp.Api.Authorization;
using Sddp.Api.Configuration;
using Sddp.Application.Features.ProjectSearch;
using Sddp.Domain.Entities;

namespace Sddp.Api.Controllers;

/// <summary>
/// How many items of the project the caller can read on each day. A day's number is the number
/// of results Project Search returns for that day, because both read the same source.
/// </summary>
[Authorize]
[Route("api/projects/{projectId:guid}/activity-calendar")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProjectActivityCalendarController(ISender sender, IScopedAuthorizationService authorization,
    DistributionInfo distribution) : BaseApiController
{
    /// <summary>The longest range, both days included: a leap year.</summary>
    public const int MaxDays = 366;

    [HttpGet]
    [ResourceScope<Project>("projectId")]
    [RequirePermission(PermissionCodes.ProjectRead)]
    [ProducesResponseType(typeof(ApiResponse<ProjectActivityCalendar>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Read(Guid projectId, [FromQuery] string? from = null, [FromQuery] string? to = null,
        [FromQuery] string? timeZone = null, CancellationToken ct = default)
    {
        var error = RequireTenantAndProject(Request.Headers["X-Tenant-Id"].FirstOrDefault(), Request.Headers["X-Project-Id"].FirstOrDefault(),
            out var tenant, out var project, "INVALID_SCOPE", "Valid tenant and project headers are required.");
        if (error is not null) return error;
        if (!Guid.TryParse(Request.Headers["X-Project-Id"].FirstOrDefault(), out var supplied) ||
            supplied != projectId || project.ToGuid() != projectId)
            return BadRequest(ApiResponse<object>.Fail("INVALID_QUERY", "Invalid project scope."));
        if (!Day(from, out var first) || !Day(to, out var last) || last < first ||
            last.DayNumber - first.DayNumber >= MaxDays || ProjectActivityTimeZone.Canonical(timeZone) is null)
            return BadRequest(ApiResponse<object>.Fail("INVALID_QUERY",
                $"Send from and to as YYYY-MM-DD, at most {MaxDays} days apart, with an IANA timeZone such as Asia/Seoul."));
        error = RequireUserId(out var user, unauthorizedIfMissing: true);
        if (error is not null) return error;
        var permissions = await authorization.GetPermissionsAsync(user, tenant, project, ct);
        var result = await sender.Send(new ProjectActivityCalendarQuery(tenant, project, user, permissions, first, last, timeZone!,
            IncludeAiConversationMessages: distribution.Edition == "ai"), ct);
        return Ok(ApiResponse<ProjectActivityCalendar>.Ok(result));

        static bool Day(string? text, out DateOnly day) =>
            DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }
}
