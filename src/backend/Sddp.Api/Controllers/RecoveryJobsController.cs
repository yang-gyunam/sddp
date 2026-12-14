using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Enums;
using Sddp.Api.Authorization;
using Sddp.Api.Services;

namespace Sddp.Api.Controllers;

/// <summary>Installation backup requests processed by the host recovery tools.</summary>
[Route("api/admin/recovery-jobs")]
[Authorize(Policy = "RequireAdmin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
[ProjectWrite(ProjectWriteKind.NoContentChange, "Recovery jobs act on the installation, not on project content.")]
public sealed class RecoveryJobsController(
    IRecoveryJobQueue queue, ITenantContext tenantContext, ILogger<RecoveryJobsController> logger) : BaseApiController
{
    private const string Scope = "Installation jobs are restricted to the configured operator account and tenant.";

    /// <summary>List up to one hundred installation recovery jobs.</summary>
    [HttpGet]
    [Authorize(Policy = "NoAIWrite")]
    [ResourceScopeExempt(Scope)]
    [ProducesResponseType<ApiResponse<IReadOnlyList<RecoveryJobResponse>>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken) =>
        RunAsync(async () => Ok(ApiResponse<IReadOnlyList<RecoveryJobResponse>>.Ok(await queue.ListAsync(cancellationToken))));

    /// <summary>Get the current state of an installation recovery job.</summary>
    [HttpGet("{id:guid}")]
    [Authorize(Policy = "NoAIWrite")]
    [ResourceScopeExempt(Scope)]
    [ProducesResponseType<ApiResponse<RecoveryJobResponse>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        RunAsync(async () => await queue.GetAsync(id, cancellationToken) is { } job
            ? Ok(ApiResponse<RecoveryJobResponse>.Ok(job))
            : NotFound());

    /// <summary>Queue a host backup or a verification of a completed managed generation.</summary>
    [HttpPost]
    [ResourceScopeExempt(Scope)]
    [MutationAuthorizationExempt(Scope)]
    [Authorize(Policy = "NoAIWrite")]
    [ProducesResponseType<ApiResponse<RecoveryJobResponse>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Enqueue(QueueRecoveryJobRequest request, CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            if (request.Id == Guid.Empty || request.Kind is not ("backup" or "verify") ||
                (request.Kind == "backup" && request.GenerationId.HasValue) ||
                (request.Kind == "verify" && (request.GenerationId is null || request.GenerationId == Guid.Empty)))
                return BadRequest(ApiResponse<object>.Fail("INVALID_RECOVERY_JOB", "Specify a job UUID and a valid backup or verification request."));

            var job = await queue.EnqueueAsync(request, cancellationToken);
            return job is not null
                ? AcceptedAtAction(nameof(Get), new { id = job.Id }, ApiResponse<RecoveryJobResponse>.Ok(job))
                : Conflict(ApiResponse<object>.Fail("RECOVERY_JOB_CONFLICT", "The job UUID conflicts or the backup generation is unavailable."));
        });

    private async Task<IActionResult> RunAsync(Func<Task<IActionResult>> action)
    {
        if (!queue.Configured)
            return NotFound();
        if (!TryGetUserId(out var user) || tenantContext.TenantId is not { } tenant ||
            !queue.IsOperator(user, tenant))
            return Forbid();

        try
        {
            return await action();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(error, "The recovery job queue could not be accessed");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                ApiResponse<object>.Fail("RECOVERY_QUEUE_UNAVAILABLE", "The host recovery job queue is unavailable."));
        }
    }
}
