using MediatR;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Application.Behaviors;
using Sddp.Application.Requests;
using Sddp.Domain.Entities;
using Sddp.Domain.Enums;

namespace Sddp.Application.Features.Artifacts.Commands;

public sealed record UpdateArtifactMetadataCommand(
    GlobalUniqueId TenantId,
    GlobalUniqueId ProjectId,
    GlobalUniqueId UserId,
    GlobalUniqueId ArtifactId,
    UpdateArtifactMetadataRequest Data)
    : ICommand<ArtifactTrackingDto>, IRepositoryBoundRequest, IAuditableRequest<ArtifactTrackingDto>,
      IProducesArtifactDescriptor<ArtifactTrackingDto>
{
    public AuditLogRequest? AuditLog { get; set; }
    public AuditLogRequest? GetAuditLogRequest(ArtifactTrackingDto response) => AuditLog;
    public GlobalUniqueId? GetDescribedArtifactId(ArtifactTrackingDto response) => ArtifactId;
}

public sealed class UpdateArtifactMetadataCommandHandler(IUnitOfWork unitOfWork)
    : IRequestHandler<UpdateArtifactMetadataCommand, ArtifactTrackingDto>
{
    public async Task<ArtifactTrackingDto> Handle(UpdateArtifactMetadataCommand request, CancellationToken cancellationToken)
    {
        var data = request.Data;
        var expected = data.ExpectedUpdatedAt
            ?? throw new ValidationException("expectedUpdatedAt", "The timestamp read before editing is required.");
        var repo = unitOfWork.Repository<ArtifactTracking>();
        var artifact = await repo.GetByIdAsync(request.ArtifactId, cancellationToken).ConfigureAwait(false);
        if (artifact is null || artifact.TenantId != request.TenantId || artifact.ProjectId != request.ProjectId || !artifact.IsActive)
            throw new NotFoundException("Artifact", request.ArtifactId.ToString());

        // PostgreSQL stores microseconds, while an immediate save response may still include 100 ns ticks.
        if (expected.UtcTicks / TimeSpan.TicksPerMicrosecond
            != artifact.UpdatedAt.ToDateTimeOffset().UtcTicks / TimeSpan.TicksPerMicrosecond)
            throw new ConflictException("The artifact changed after you opened it. Reload the artifact.");

        if (!Enum.TryParse<ArtifactType>(data.ArtifactType, out var type) || Enum.GetName(type) != data.ArtifactType)
            throw new ValidationException("artifactType", "Use a supported artifact type name.");
        if (data.EntityName != artifact.EntityName
            && (string.IsNullOrWhiteSpace(data.EntityName)
                || data.EntityName.EnumerateRunes().Count() > ArtifactTracking.EntityNameMaxLength || data.EntityName.Contains('\0')))
            throw new ValidationException("entityName", $"Enter an entity name of at most {ArtifactTracking.EntityNameMaxLength} characters.");

        var specId = GlobalUniqueId.FromGuid(data.SpecId);
        var glossary = ToId(data.GlossaryTermId);
        var conversation = ToId(data.SourceConversationId);
        var requirement = ToId(data.SourceRequirementId);
        var owner = ToId(data.OwnerUserId);
        var path = ArtifactReferenceAccess.PathForWrite(data.ArtifactPath, artifact);
        await ArtifactReferenceAccess.ValidateChangesAsync(unitOfWork, request.TenantId, request.ProjectId,
            request.UserId, artifact, specId, path, glossary, conversation, requirement, owner,
            cancellationToken).ConfigureAwait(false);

        if ((specId != artifact.SpecId || path != artifact.ArtifactPath) && await repo.CountAsync(
                other => other.TenantId == request.TenantId && other.ProjectId == request.ProjectId
                    && other.IsActive && other.Id != request.ArtifactId && other.SpecId == specId
                    && other.ArtifactPath == path, cancellationToken).ConfigureAwait(false) > 0)
        {
            throw new ConflictException("An active artifact already tracks this path and specification.");
        }

        if (specId != artifact.SpecId) artifact.SetSpec(specId);
        if (path != artifact.ArtifactPath) artifact.UpdatePath(path);
        if (type != artifact.ArtifactType) artifact.UpdateArtifactType(type);
        if (data.EntityName != artifact.EntityName) artifact.UpdateEntityName(data.EntityName);
        if (glossary != artifact.GlossaryTermId) artifact.SetGlossaryTerm(glossary);
        if (conversation != artifact.SourceConversationId) artifact.SetSourceConversation(conversation);
        if (requirement != artifact.SourceRequirementId) artifact.SetSourceRequirement(requirement);
        if (owner != artifact.OwnerUserId) artifact.SetOwner(owner);
        artifact.SetUpdatedBy(request.UserId);

        await repo.UpdateAsync(artifact, cancellationToken).ConfigureAwait(false);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        request.AuditLog = new AuditLogRequest(request.UserId, "update", "artifact", artifact.Id,
            new { artifact.ArtifactPath, artifact.ArtifactType, artifact.SpecId }, request.TenantId, request.ProjectId);
        return ArtifactMapping.MapToDto(artifact);
    }

    private static GlobalUniqueId? ToId(Guid? id) => id.HasValue ? GlobalUniqueId.FromGuid(id.Value) : null;
}
