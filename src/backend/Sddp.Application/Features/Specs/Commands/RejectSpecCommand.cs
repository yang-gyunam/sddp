using MediatR;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Application.Requests;
using Sddp.Domain.Entities;

namespace Sddp.Application.Features.Specs.Commands;

/// <summary>
/// spec
/// </summary>
public sealed record RejectSpecCommand(
    GlobalUniqueId TenantId,
    GlobalUniqueId ProjectId,
    GlobalUniqueId SpecId,
    GlobalUniqueId UserId,
    string? Reason,
    string? Category = null,
    string? ExpectedVersion = null) : ICommand<SpecDto?>, IAuditableRequest<SpecDto?>, IReindexesSpecs<SpecDto?>
{
    // A status change moves updated_at and the version, which retires the current index.
    public IReadOnlyList<Guid> GetReindexedSpecIds(SpecDto? response) => response is null ? [] : [SpecId.ToGuid()];

    public AuditLogRequest? AuditLog { get; set; }

    public AuditLogRequest? GetAuditLogRequest(SpecDto? response) => AuditLog;
}

public sealed class RejectSpecCommandHandler : IRequestHandler<RejectSpecCommand, SpecDto?>
{
    private readonly IUnitOfWork _unitOfWork;

    public RejectSpecCommandHandler(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<SpecDto?> Handle(RejectSpecCommand request, CancellationToken cancellationToken)
    {
        var specRepo = _unitOfWork.Repository<Spec>();

        var spec = await (specRepo.GetByIdAsync(request.SpecId, cancellationToken)).ConfigureAwait(false);
        if (spec is null
            || spec.TenantId != request.TenantId
            || spec.ProjectId != request.ProjectId
            || !spec.IsActive)
        {
            return null;
        }

        var reviewVersion = spec.Version.ToString();
        if (request.ExpectedVersion is { } expected && expected != reviewVersion)
            throw new ConflictException("The specification changed after you opened the review. Reload its latest version.");

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        var previousStatus = spec.Status;
        var rejectResult = spec.Reject(reason, request.Category);
        rejectResult.EnsureSuccess("REJECT_ERROR");
        spec.SetUpdatedBy(request.UserId);
        spec.RecordStatusChange(request.UserId, previousStatus, spec.Status, reason);

        await (specRepo.UpdateAsync(spec, cancellationToken)).ConfigureAwait(false);
        await (_unitOfWork.SaveChangesAsync(cancellationToken)).ConfigureAwait(false);

        request.AuditLog = new AuditLogRequest(
            request.UserId,
            "status",
            "spec",
            spec.Id,
            new
            {
                from = previousStatus.ToString(),
                to = spec.Status.ToString(),
                reason,
                category = request.Category,
                reviewVersion
            },
            request.TenantId,
            request.ProjectId);

        return SpecMapping.MapToDto(spec);
    }
}
