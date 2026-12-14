using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sddp.Abstractions.Constants;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Exceptions;
using Sddp.Api.Authorization;
using Sddp.Api.Services;
using Sddp.Domain.Entities;

namespace Sddp.Api.Controllers;

/// <summary>
/// Doc page helpers. Rendering reads no stored data: callers send Markdown they already read
/// through each item's own API, so item permissions stay with those APIs.
/// </summary>
[Authorize]
[Route("api/projects/{projectId}/doc")]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class DocController : BaseApiController
{
    private const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>Render Markdown fields to sanitized HTML (raw HTML escaped, unsafe URLs removed).</summary>
    [ProjectWrite(ProjectWriteKind.NoContentChange, "Renders markdown from the submitted fields and stores nothing.")]
    [HttpPost("markdown")]
    [ResourceScope<Project>("projectId")]
    [RequirePermission(PermissionCodes.ProjectRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<DocMarkdownResponseDto>), StatusCodes.Status200OK)]
    public IActionResult RenderMarkdown(Guid projectId, [FromBody] DocMarkdownRequestDto dto)
    {
        var error = RequireTenantAndProject(Request.Headers["X-Tenant-Id"], Request.Headers["X-Project-Id"],
            out _, out var project, "INVALID_DOC_SCOPE", "Valid X-Tenant-Id and X-Project-Id headers are required.");
        if (error is not null) return error;
        if (projectId != project.ToGuid())
            return BadRequest(ApiResponse<object>.Fail("PROJECT_SCOPE_MISMATCH", "Route projectId must match X-Project-Id."));
        var fields = dto.Fields ?? new Dictionary<string, string?>();
        if (fields.Count > 200)
            throw new ValidationException("fields", "At most 200 fields can be rendered at once.");
        var size = fields.Sum(field => Encoding.UTF8.GetByteCount(field.Key) + Encoding.UTF8.GetByteCount(field.Value ?? ""));
        if (size > MaxBytes)
            throw new ValidationException("fields", "Maximum Markdown size is 2 MiB.");
        var html = fields.ToDictionary(field => field.Key, field => DocMarkdown.ToHtml(field.Value), StringComparer.Ordinal);
        return Ok(ApiResponse<DocMarkdownResponseDto>.Ok(new DocMarkdownResponseDto(html)));
    }
}
