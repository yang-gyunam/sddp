using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sddp.Abstractions.Constants;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Models.Specs;
using Sddp.Api.Authorization;
using Sddp.Infrastructure.Services.Content;
using Sddp.Infrastructure.Services.Specs;
using YamlDotNet.Core;

namespace Sddp.Api.Controllers;

/// <summary>
/// Spec content Markdown codec without persistence. Only Markdown exported by SDDP (front matter and
/// section markers) is accepted. Same input limits and policies as the spec YAML codec.
/// </summary>
[Authorize]
[Route("api/specs/markdown")]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProjectWrite(ProjectWriteKind.NoContentChange, "Converts text between formats and stores nothing.")]
public sealed class SpecMarkdownController : BaseApiController
{
    /// <summary>Validate exported spec Markdown (text or original file bytes) without saving.</summary>
    [HttpPost("decode")]
    [ResourceScopeExempt("Stateless codec: reads no stored resource; the permission is evaluated for the X-Project-Id project.")]
    [RequirePermission(PermissionCodes.SpecRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<SpecContentDto>), StatusCodes.Status200OK)]
    public IActionResult Decode(
        [FromHeader(Name = "X-Tenant-Id")] string? tenantIdHeader,
        [FromHeader(Name = "X-Project-Id")] string? projectIdHeader,
        [FromBody] DecodeContentYamlDto dto)
    {
        var error = Scope(tenantIdHeader, projectIdHeader);
        if (error is not null) return error;
        try
        {
            var text = ContentYaml.DecodeInput(dto.Text, dto.ContentBase64);
            var content = SpecMarkdown.Read(text, out var inputSchemaVersion, out var diagnostics);
            return Ok(ApiResponse<SpecContentDto>.Ok(new(content, inputSchemaVersion, diagnostics)));
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or YamlException)
        {
            throw new ValidationException("markdown", ex.Message);
        }
    }

    /// <summary>Encode spec content as marked Markdown without saving.</summary>
    [HttpPost("encode")]
    [ResourceScopeExempt("Stateless codec: reads no stored resource; the permission is evaluated for the X-Project-Id project.")]
    [RequirePermission(PermissionCodes.SpecRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<ContentYamlDto>), StatusCodes.Status200OK)]
    public IActionResult Encode(
        [FromHeader(Name = "X-Tenant-Id")] string? tenantIdHeader,
        [FromHeader(Name = "X-Project-Id")] string? projectIdHeader,
        [FromBody] SpecContent content)
    {
        var error = Scope(tenantIdHeader, projectIdHeader);
        if (error is not null) return error;
        if (content is null) throw new ValidationException("content", "Expected spec content.");
        try
        {
            return Ok(ApiResponse<ContentYamlDto>.Ok(new(SpecMarkdown.Write(content))));
        }
        catch (InvalidDataException ex)
        {
            throw new ValidationException("content", ex.Message);
        }
    }

    private IActionResult? Scope(string? tenantIdHeader, string? projectIdHeader) =>
        RequireTenantId(tenantIdHeader, out _)
        ?? RequireProjectId(projectIdHeader, out _)
        ?? RequireUserId(out _);
}
