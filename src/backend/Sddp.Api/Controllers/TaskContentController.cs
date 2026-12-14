using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sddp.Abstractions.Constants;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Models.Tasks;
using Sddp.Api.Authorization;
using Sddp.Infrastructure.Services.Content;
using Sddp.Infrastructure.Services.Tasks;
using YamlDotNet.Core;

namespace Sddp.Api.Controllers;

/// <summary>
/// Task content YAML and Markdown codecs without persistence. Same contract as the spec codecs:
/// no saving, 2 MiB input, original bytes accepted, only files exported by SDDP.
/// </summary>
[Authorize]
[Route("api/tasks")]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProjectWrite(ProjectWriteKind.NoContentChange, "Converts text between formats and stores nothing.")]
public sealed class TaskContentController : BaseApiController
{
    private const string Exempt = "Stateless codec: reads no stored resource; the permission is evaluated for the X-Project-Id project.";

    /// <summary>Validate Task content YAML text or original file bytes without saving.</summary>
    [HttpPost("yaml/decode")]
    [ResourceScopeExempt(Exempt)]
    [RequirePermission(PermissionCodes.TaskRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<TaskContentDto>), StatusCodes.Status200OK)]
    public IActionResult DecodeYaml(
        [FromHeader(Name = "X-Tenant-Id")] string? tenantIdHeader,
        [FromHeader(Name = "X-Project-Id")] string? projectIdHeader,
        [FromBody] DecodeContentYamlDto dto) =>
        Decode(tenantIdHeader, projectIdHeader, dto, "yaml", text =>
        {
            var content = TaskYaml.ReadAny(text, out var version);
            return new TaskContentDto(content, version, []);
        });

    /// <summary>Encode Task content with the canonical YAML codec without saving.</summary>
    [HttpPost("yaml/encode")]
    [ResourceScopeExempt(Exempt)]
    [RequirePermission(PermissionCodes.TaskRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<ContentYamlDto>), StatusCodes.Status200OK)]
    public IActionResult EncodeYaml(
        [FromHeader(Name = "X-Tenant-Id")] string? tenantIdHeader,
        [FromHeader(Name = "X-Project-Id")] string? projectIdHeader,
        [FromBody] TaskContent content) =>
        Encode(tenantIdHeader, projectIdHeader, content, TaskYaml.Write);

    /// <summary>Validate exported Task Markdown (text or original file bytes) without saving.</summary>
    [HttpPost("markdown/decode")]
    [ResourceScopeExempt(Exempt)]
    [RequirePermission(PermissionCodes.TaskRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<TaskContentDto>), StatusCodes.Status200OK)]
    public IActionResult DecodeMarkdown(
        [FromHeader(Name = "X-Tenant-Id")] string? tenantIdHeader,
        [FromHeader(Name = "X-Project-Id")] string? projectIdHeader,
        [FromBody] DecodeContentYamlDto dto) =>
        Decode(tenantIdHeader, projectIdHeader, dto, "markdown", text =>
        {
            var content = TaskMarkdown.Read(text, out var version, out var diagnostics);
            return new TaskContentDto(content, version, diagnostics);
        });

    /// <summary>Encode Task content as marked Markdown without saving.</summary>
    [HttpPost("markdown/encode")]
    [ResourceScopeExempt(Exempt)]
    [RequirePermission(PermissionCodes.TaskRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<ContentYamlDto>), StatusCodes.Status200OK)]
    public IActionResult EncodeMarkdown(
        [FromHeader(Name = "X-Tenant-Id")] string? tenantIdHeader,
        [FromHeader(Name = "X-Project-Id")] string? projectIdHeader,
        [FromBody] TaskContent content) =>
        Encode(tenantIdHeader, projectIdHeader, content, TaskMarkdown.Write);

    private IActionResult Decode(string? tenantIdHeader, string? projectIdHeader, DecodeContentYamlDto dto, string field,
        Func<string, TaskContentDto> read)
    {
        var error = Scope(tenantIdHeader, projectIdHeader);
        if (error is not null) return error;
        try
        {
            return Ok(ApiResponse<TaskContentDto>.Ok(read(ContentYaml.DecodeInput(dto.Text, dto.ContentBase64))));
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or YamlException)
        {
            throw new ValidationException(field, ex.Message);
        }
    }

    private IActionResult Encode(string? tenantIdHeader, string? projectIdHeader, TaskContent? content,
        Func<TaskContent, string> write)
    {
        var error = Scope(tenantIdHeader, projectIdHeader);
        if (error is not null) return error;
        if (content is null) throw new ValidationException("content", "Expected Task content.");
        try
        {
            return Ok(ApiResponse<ContentYamlDto>.Ok(new(write(content))));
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
