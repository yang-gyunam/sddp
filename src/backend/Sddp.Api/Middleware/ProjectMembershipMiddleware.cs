using System.Text.Json;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Interfaces;
using Sddp.Api.Authorization;
using Sddp.Api.Services;
using Sddp.Domain.Entities;

namespace Sddp.Api.Middleware;

/// <summary>
/// Project membership validation middleware.
/// When X-Project-Id is present, it verifies that the current user belongs to that project.
/// Admin users can access all projects and bypass this check.
/// </summary>
public class ProjectMembershipMiddleware
{
    private static readonly RoleType[] AdminRoles = [RoleType.Admin];

    private readonly RequestDelegate _next;
    private readonly ILogger<ProjectMembershipMiddleware> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public ProjectMembershipMiddleware(RequestDelegate next, ILogger<ProjectMembershipMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ITenantContext tenantContext,
        IUnitOfWork unitOfWork,
        IScopedAuthorizationService authorizationService)
    {
        // Skip if not authenticated
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await _next(context);
            return;
        }

        // Skip if no project context
        if (!tenantContext.ProjectId.HasValue)
        {
            await _next(context);
            return;
        }

        var userId = tenantContext.UserId;
        if (!userId.HasValue)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                JsonSerializer.Serialize(new
                {
                    success = false,
                    errorCode = "FORBIDDEN",
                    errorMessage = "User identity not found"
                }, JsonOptions));
            return;
        }

        var projectId = tenantContext.ProjectId.Value;

        // A discarded project is gone for everyone, admins included. Header-scoped endpoints never
        // read the project row, so without this a tab opened before the discard could keep writing
        // into the project.
        var discarded = await unitOfWork.Repository<Project>().FindIncludingInactiveAsync(
            project => project.Id == projectId && !project.IsActive,
            context.RequestAborted);
        if (discarded.Count > 0)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                JsonSerializer.Serialize(new
                {
                    success = false,
                    errorCode = "PROJECT_NOT_FOUND",
                    errorMessage = "Project not found"
                }, JsonOptions));
            return;
        }

        if (tenantContext.TenantId.HasValue
            && await authorizationService.HasAnyRoleAsync(
                userId.Value,
                tenantContext.TenantId.Value,
                projectId,
                AdminRoles,
                context.RequestAborted))
        {
            await _next(context);
            return;
        }

        var isMember = await unitOfWork.Repository<ProjectMember>().CountAsync(
            member => member.UserId == userId.Value && member.ProjectId == projectId && member.IsActive,
            context.RequestAborted) > 0;

        if (!isMember)
        {
            _logger.LogWarning(
                "Project membership denied: UserId={UserId}, ProjectId={ProjectId}",
                userId, projectId);

            var scopeWasDerived = context.Items.ContainsKey(ResourceScopeMiddleware.DerivedItemKey);

            context.Response.StatusCode = scopeWasDerived
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                JsonSerializer.Serialize(
                    scopeWasDerived
                        ? new
                        {
                            success = false,
                            errorCode = "NOT_FOUND",
                            errorMessage = "Resource not found."
                        }
                        : new
                        {
                            success = false,
                            errorCode = "FORBIDDEN",
                            errorMessage = "Not a member of this project"
                        },
                    JsonOptions));
            return;
        }

        await _next(context);
    }
}

/// <summary>
/// Project membership middleware extension methods.
/// </summary>
public static class ProjectMembershipMiddlewareExtensions
{
    /// <summary>
    /// Adds project membership middleware to the pipeline.
    /// Call this after UseTenantContext().
    /// </summary>
    public static IApplicationBuilder UseProjectMembership(this IApplicationBuilder app)
    {
        return app.UseMiddleware<ProjectMembershipMiddleware>();
    }
}
