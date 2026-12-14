using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sddp.Abstractions.Constants;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Models.Glossary;
using Sddp.Api.Authorization;
using Sddp.Infrastructure.Services.Content;
using Sddp.Infrastructure.Services.Glossary;
using YamlDotNet.Core;

namespace Sddp.Api.Controllers;

/// <summary>
/// Glossary content YAML and Markdown codecs without persistence. Same contract as the spec codecs:
/// no saving, 2 MiB input, original bytes accepted, only files exported by SDDP.
/// </summary>
[Authorize]
[Route("api/glossary")]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProjectWrite(ProjectWriteKind.NoContentChange, "Converts text between formats and stores nothing.")]
public sealed class GlossaryContentController : BaseApiController
{
    private const string Exempt = "Stateless codec: reads no stored resource; the permission is evaluated for the X-Project-Id project.";

    /// <summary>Validate glossary content YAML text or original file bytes without saving.</summary>
    [HttpPost("yaml/decode")]
    [ResourceScopeExempt(Exempt)]
    [RequirePermission(PermissionCodes.GlossaryRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<GlossaryContentDto>), StatusCodes.Status200OK)]
    public IActionResult DecodeYaml(
        [FromHeader(Name = "X-Tenant-Id")] string? tenantIdHeader,
        [FromHeader(Name = "X-Project-Id")] string? projectIdHeader,
        [FromBody] DecodeContentYamlDto dto) =>
        Decode(tenantIdHeader, projectIdHeader, dto, "yaml", text =>
        {
            var content = GlossaryYaml.ReadAny(text, out var version);
            return new GlossaryContentDto(content, version, []);
        });

    /// <summary>Encode glossary content with the canonical YAML codec without saving.</summary>
    [HttpPost("yaml/encode")]
    [ResourceScopeExempt(Exempt)]
    [RequirePermission(PermissionCodes.GlossaryRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<ContentYamlDto>), StatusCodes.Status200OK)]
    public IActionResult EncodeYaml(
        [FromHeader(Name = "X-Tenant-Id")] string? tenantIdHeader,
        [FromHeader(Name = "X-Project-Id")] string? projectIdHeader,
        [FromBody] GlossaryContent content) =>
        Encode(tenantIdHeader, projectIdHeader, content, GlossaryYaml.Write);

    /// <summary>Validate exported glossary Markdown (text or original file bytes) without saving.</summary>
    [HttpPost("markdown/decode")]
    [ResourceScopeExempt(Exempt)]
    [RequirePermission(PermissionCodes.GlossaryRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<GlossaryContentDto>), StatusCodes.Status200OK)]
    public IActionResult DecodeMarkdown(
        [FromHeader(Name = "X-Tenant-Id")] string? tenantIdHeader,
        [FromHeader(Name = "X-Project-Id")] string? projectIdHeader,
        [FromBody] DecodeContentYamlDto dto) =>
        Decode(tenantIdHeader, projectIdHeader, dto, "markdown", text =>
        {
            var content = GlossaryMarkdown.Read(text, out var version, out var diagnostics);
            return new GlossaryContentDto(content, version, diagnostics);
        });

    /// <summary>Encode glossary content as marked Markdown without saving.</summary>
    [HttpPost("markdown/encode")]
    [ResourceScopeExempt(Exempt)]
    [RequirePermission(PermissionCodes.GlossaryRead)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType(typeof(ApiResponse<ContentYamlDto>), StatusCodes.Status200OK)]
    public IActionResult EncodeMarkdown(
        [FromHeader(Name = "X-Tenant-Id")] string? tenantIdHeader,
        [FromHeader(Name = "X-Project-Id")] string? projectIdHeader,
        [FromBody] GlossaryContent content) =>
        Encode(tenantIdHeader, projectIdHeader, content, GlossaryMarkdown.Write);

    private IActionResult Decode(string? tenantIdHeader, string? projectIdHeader, DecodeContentYamlDto dto, string field,
        Func<string, GlossaryContentDto> read)
    {
        var error = Scope(tenantIdHeader, projectIdHeader);
        if (error is not null) return error;
        try
        {
            return Ok(ApiResponse<GlossaryContentDto>.Ok(read(ContentYaml.DecodeInput(dto.Text, dto.ContentBase64))));
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or YamlException)
        {
            throw new ValidationException(field, ex.Message);
        }
    }

    private IActionResult Encode(string? tenantIdHeader, string? projectIdHeader, GlossaryContent? content,
        Func<GlossaryContent, string> write)
    {
        var error = Scope(tenantIdHeader, projectIdHeader);
        if (error is not null) return error;
        if (content is null) throw new ValidationException("content", "Expected glossary content.");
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
