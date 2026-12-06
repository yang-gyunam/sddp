using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Application.Features.References;
using Sddp.Application.Features.Users;
using Sddp.Domain.Entities;

namespace Sddp.Application.Features.Tasks;

internal static class TaskReferenceAccess
{
    internal static async Task<GlobalUniqueId?> ResolveAssigneeAsync(IUnitOfWork unitOfWork, GlobalUniqueId tenantId,
        GlobalUniqueId? projectId, string? value, GlobalUniqueId? current, CancellationToken cancellationToken)
    {
        if (value is null) return current;
        if (value.Length == 0) return null;
        if (!GlobalUniqueId.TryParse(value, out var id) || id.IsEmpty)
            throw new ValidationException("assigneeId", "Invalid assignee ID format.");
        if (id == current) return current;

        var user = await unitOfWork.Repository<User>().GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (projectId is { } project)
        {
            if (user is not { IsActive: true }
                || !await ProjectReferenceAccess.IsActiveProjectMemberAsync(unitOfWork, project, id, cancellationToken).ConfigureAwait(false))
                throw new ValidationException("assigneeId", "Assignee is not a member of this project.");
            return id;
        }

        if (user is not { IsActive: true }
            || !await TenantUserScope.IsMemberAsync(unitOfWork, id, tenantId, cancellationToken).ConfigureAwait(false))
            throw new ValidationException("assigneeId", "Assignee is not a member of this tenant.");
        return id;
    }

    internal static async Task<GlobalUniqueId?> ResolveCategoryAsync(IUnitOfWork unitOfWork, GlobalUniqueId tenantId,
        GlobalUniqueId userId, string? value, GlobalUniqueId? current, CancellationToken cancellationToken)
    {
        if (value is null) return current;
        if (value.Length == 0) return null;
        if (!GlobalUniqueId.TryParse(value, out var id) || id.IsEmpty)
            throw new ValidationException("categoryId", "Invalid category ID format.");
        if (id == current) return current;

        var category = await unitOfWork.Repository<TaskCategory>().GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (category is null || !category.IsActive || category.TenantId != tenantId || category.UserId != userId)
            throw new ValidationException("categoryId", "Task category not found.");
        return id;
    }
}
