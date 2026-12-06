using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Application.Features.References;
using Sddp.Domain.Entities;

namespace Sddp.Application.Features.Glossary;

/// <summary>Resolves changed glossary references before any current version is expired.</summary>
internal static class GlossaryReferenceAccess
{
    public static async Task ApplyAsync(IUnitOfWork unitOfWork, GlossaryTerm target, GlobalUniqueId userId,
        string? specId, string? conversationId, string? requirementId, string? ownerId,
        List<string>? relatedIds, CancellationToken cancellationToken)
    {
        var tenantId = target.TenantId;
        var projectId = target.ProjectId;
        if (specId is not null)
            target.SetSourceSpec(await ChangedReferenceAsync(specId, target.SourceSpecId, id =>
                ProjectReferenceAccess.RequireSpecAsync(unitOfWork, tenantId, projectId, id, cancellationToken)).ConfigureAwait(false));
        if (conversationId is not null)
            target.SetSourceConversation(await ChangedReferenceAsync(conversationId, target.SourceConversationId, id =>
                ProjectReferenceAccess.RequireConversationAsync(unitOfWork, tenantId, projectId, userId, id, cancellationToken)).ConfigureAwait(false));
        if (requirementId is not null)
            target.SetSourceRequirement(await ChangedReferenceAsync(requirementId, target.SourceRequirementId, id =>
                ProjectReferenceAccess.RequireRequirementAsync(unitOfWork, tenantId, projectId, id, cancellationToken)).ConfigureAwait(false));
        if (ownerId is not null)
            target.SetOwner(await ChangedReferenceAsync(ownerId, target.OwnerUserId, id =>
                ProjectReferenceAccess.RequireProjectMemberAsync(unitOfWork, projectId, id, cancellationToken)).ConfigureAwait(false));
        if (relatedIds is not null)
        {
            var ids = relatedIds.Select(ParseRelatedTerm).ToList();
            await ProjectReferenceAccess.RequireGlossaryTermsAsync(unitOfWork, tenantId, projectId,
                ids.Except(target.RelatedTermIds).ToArray(), cancellationToken).ConfigureAwait(false);
            target.SetRelatedTerms(ids).EnsureSuccess("VALIDATION_ERROR");
        }
    }

    private static async Task<GlobalUniqueId?> ChangedReferenceAsync(string value, GlobalUniqueId? current,
        Func<string, Task<GlobalUniqueId>> require)
    {
        if (value.Length == 0) return null;
        if (GlobalUniqueId.TryParse(value, out var id) && id == current) return current;
        return await require(value).ConfigureAwait(false);
    }

    private static GlobalUniqueId ParseRelatedTerm(string value) =>
        GlobalUniqueId.TryParse(value, out var id)
            ? id
            : throw new SddpException("VALIDATION_ERROR", "Invalid related term ID format");
}
