using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Interfaces;
using Sddp.Api.Authorization;
using Sddp.Api.Services;
using Sddp.Domain.Entities;

using Sddp.Api.Security;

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
        IMemoryCache cache,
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

        async Task<bool> ReadMembershipAsync()
        {
            var memberRepo = unitOfWork.Repository<ProjectMember>();
            var count = await memberRepo.CountAsync(
                m => m.UserId == userId.Value && m.ProjectId == projectId && m.IsActive);
            return count > 0;
        }

        // A recently revoked membership is read from the database until its record expires, so a
        // "yes" cached by a request that raced the revocation cannot reopen the project.
        var isMember = ProjectMembershipCache.IsRevoked(cache, userId.Value, projectId)
            ? await ReadMembershipAsync()
            : await cache.GetOrCreateAsync(ProjectMembershipCache.Key(userId.Value, projectId), async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = ProjectMembershipCache.Duration;
                return await ReadMembershipAsync();
            });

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
