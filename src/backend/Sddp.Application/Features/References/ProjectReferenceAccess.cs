using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Application.Features.Conversations;
using Sddp.Domain.Entities;

namespace Sddp.Application.Features.References;

/// <summary>
/// Re-checks the references a save asks to link. A reference id can arrive from an imported file,
/// so existence alone is not enough: a requirement must be a current item of the same project, a
/// conversation must be in the same tenant and project scope and readable by the caller (private
/// conversations require active membership), and a user must be an active member of the project.
/// Missing and invisible answer the same way.
/// </summary>
internal static class ProjectReferenceAccess
{
    public static async Task<GlobalUniqueId> RequireSpecAsync(IUnitOfWork unitOfWork, GlobalUniqueId tenantId,
        GlobalUniqueId projectId, string value, CancellationToken cancellationToken)
    {
        if (!GlobalUniqueId.TryParse(value, out var id))
            throw new SddpException("VALIDATION_ERROR", "Invalid specification ID format");
        var spec = await unitOfWork.Repository<Spec>().GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (spec is null || spec.TenantId != tenantId || spec.ProjectId != projectId
            || !spec.IsActive || spec.ValidTo is not null)
            throw new SddpException("VALIDATION_ERROR", "Specification not found");
        return id;
    }

    public static async Task RequireGlossaryTermsAsync(IUnitOfWork unitOfWork, GlobalUniqueId tenantId,
        GlobalUniqueId projectId, IReadOnlyCollection<GlobalUniqueId> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
            return;

        var visible = await unitOfWork.Repository<GlossaryTerm>().CountAsync(
            term => term.TenantId == tenantId && term.ProjectId == projectId
                && term.IsActive && term.ValidTo == null && ids.Contains(term.Id),
            cancellationToken).ConfigureAwait(false);
        if (visible != ids.Count)
            throw new SddpException("VALIDATION_ERROR", "Related term not found");
    }

    public static async Task<GlobalUniqueId> RequireRequirementAsync(IUnitOfWork unitOfWork, GlobalUniqueId tenantId,
        GlobalUniqueId projectId, string value, CancellationToken cancellationToken)
    {
        if (!GlobalUniqueId.TryParse(value, out var id))
            throw new SddpException("VALIDATION_ERROR", "Invalid requirement ID format");
        var requirement = await unitOfWork.Repository<Requirement>().GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (requirement is null || requirement.TenantId != tenantId || requirement.ProjectId != projectId
            || !requirement.IsActive || requirement.ValidTo is not null)
            throw new SddpException("VALIDATION_ERROR", "Requirement not found");
        return id;
    }

    public static async Task<GlobalUniqueId> RequireConversationAsync(IUnitOfWork unitOfWork, GlobalUniqueId tenantId,
        GlobalUniqueId projectId, GlobalUniqueId userId, string value, CancellationToken cancellationToken)
    {
        if (!GlobalUniqueId.TryParse(value, out var id))
            throw new SddpException("VALIDATION_ERROR", "Invalid Conversation ID format");
        var conversation = await unitOfWork.Repository<Conversation>().GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (conversation is null || conversation.TenantId != tenantId || !conversation.IsActive
            || conversation.ProjectId is { } conversationProject && conversationProject != projectId
            || !await ConversationVisibilityPolicy.CanAccessAsync(unitOfWork, conversation, userId, cancellationToken).ConfigureAwait(false))
            throw new SddpException("VALIDATION_ERROR", "Conversation not found");
        return id;
    }

    public static async Task<GlobalUniqueId> RequireProjectMemberAsync(IUnitOfWork unitOfWork, GlobalUniqueId projectId,
        string value, CancellationToken cancellationToken)
    {
        if (!GlobalUniqueId.TryParse(value, out var id))
            throw new SddpException("VALIDATION_ERROR", "Invalid owner user ID format");
        if (!await IsActiveProjectMemberAsync(unitOfWork, projectId, id, cancellationToken).ConfigureAwait(false))
            throw new SddpException("VALIDATION_ERROR", "Owner is not a member of this project");
        return id;
    }

    public static async Task<bool> IsActiveProjectMemberAsync(IUnitOfWork unitOfWork, GlobalUniqueId projectId,
        GlobalUniqueId userId, CancellationToken cancellationToken) =>
        await unitOfWork.Repository<ProjectMember>()
            .CountAsync(m => m.ProjectId == projectId && m.UserId == userId && m.IsActive, cancellationToken).ConfigureAwait(false) > 0;
}
