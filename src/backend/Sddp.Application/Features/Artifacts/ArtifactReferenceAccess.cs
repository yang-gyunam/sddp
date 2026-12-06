using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Application.Features.References;
using Sddp.Domain.Entities;

namespace Sddp.Application.Features.Artifacts;

internal static class ArtifactReferenceAccess
{
    internal static string PathForWrite(string? path, ArtifactTracking? current) =>
        (path == current?.ArtifactPath ? path : path?.Trim()) ?? string.Empty;

    internal static async Task ValidateChangesAsync(IUnitOfWork unitOfWork, GlobalUniqueId tenantId,
        GlobalUniqueId projectId, GlobalUniqueId userId, ArtifactTracking? current, GlobalUniqueId specId,
        string path, GlobalUniqueId? glossaryTermId, GlobalUniqueId? conversationId,
        GlobalUniqueId? requirementId, GlobalUniqueId? ownerId, CancellationToken ct)
    {
        if (path != current?.ArtifactPath)
            RequireRelativeFilePath(path);

        if (specId != current?.SpecId)
            await ProjectReferenceAccess.RequireSpecAsync(unitOfWork, tenantId, projectId, specId.ToString(), ct).ConfigureAwait(false);
        if (glossaryTermId is { } term && term != current?.GlossaryTermId)
            await ProjectReferenceAccess.RequireGlossaryTermsAsync(unitOfWork, tenantId, projectId, [term], ct).ConfigureAwait(false);
        if (conversationId is { } conversation && conversation != current?.SourceConversationId)
            await ProjectReferenceAccess.RequireConversationAsync(unitOfWork, tenantId, projectId, userId, conversation.ToString(), ct).ConfigureAwait(false);
        if (requirementId is { } requirement && requirement != current?.SourceRequirementId)
            await ProjectReferenceAccess.RequireRequirementAsync(unitOfWork, tenantId, projectId, requirement.ToString(), ct).ConfigureAwait(false);
        if (ownerId is { } owner && owner != current?.OwnerUserId)
            await ProjectReferenceAccess.RequireProjectMemberAsync(unitOfWork, projectId, owner.ToString(), ct).ConfigureAwait(false);
    }

    private static void RequireRelativeFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.EnumerateRunes().Count() > 500 || path.Contains('\\')
            || path.Any(char.IsControl) || (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]))
            || path.Split('/').Any(part => part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ValidationException("artifactPath", "Use a repository-relative file path with '/' separators.");
        }
    }
}
