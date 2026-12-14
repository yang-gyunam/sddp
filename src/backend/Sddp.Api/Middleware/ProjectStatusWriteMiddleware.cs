using System.Linq.Expressions;
using System.Text.Json;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Api.Authorization;
using Sddp.Api.Constants;
using Sddp.Api.Services;
using Sddp.Domain.Entities;

namespace Sddp.Api.Middleware;

/// <summary>
/// Refuses a write the project's status does not allow (the lifecycle table): content only while
/// Active, settings while Planning or Active, membership until Archived.
///
/// Runs after UseAuthorization, so authentication, membership, permission and the discarded-project
/// 404 answer first and only a caller who could otherwise write sees 409. The project is the one
/// the scope middlewares already settled on. Reads (GET, HEAD, OPTIONS) and requests without a
/// project pass through. An endpoint that declares nothing is treated as a content write.
/// </summary>
public sealed class ProjectStatusWriteMiddleware
{
    public const string ErrorCode = ApiErrorCodes.Project.ProjectNotActive;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly RequestDelegate _next;

    public ProjectStatusWriteMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, ITenantContext tenantContext, IUnitOfWork unitOfWork)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(unitOfWork);

        var method = context.Request.Method;
        if (context.User.Identity?.IsAuthenticated != true
            || HttpMethods.IsGet(method)
            || HttpMethods.IsHead(method)
            || HttpMethods.IsOptions(method)
            || HttpMethods.IsTrace(method)
            || tenantContext.ProjectId is not { } projectId)
        {
            await (_next(context)).ConfigureAwait(false);
            return;
        }

        var endpoint = context.GetEndpoint();
        if (endpoint is null)
        {
            await (_next(context)).ConfigureAwait(false);
            return;
        }

        var kind = endpoint.Metadata.GetMetadata<ProjectWriteAttribute>()?.Kind ?? ProjectWriteKind.Content;
        if (kind is ProjectWriteKind.Lifecycle or ProjectWriteKind.NoContentChange)
        {
            await (_next(context)).ConfigureAwait(false);
            return;
        }

        // Count rather than load on the allowed path: loading would leave the project tracked in
        // the request's DbContext before the handler runs.
        var projects = unitOfWork.Repository<Project>();
        var allowed = await (projects.CountAsync(AllowedProject(projectId, kind), context.RequestAborted))
            .ConfigureAwait(false) > 0;
        if (allowed)
        {
            await (_next(context)).ConfigureAwait(false);
            return;
        }

        // The request is refused from here, so loading the row for the message is harmless. A
        // project that does not exist (an admin naming an unknown id) is left to the handler's 404.
        var project = await (projects.GetByIdAsync(projectId, context.RequestAborted)).ConfigureAwait(false);
        if (project is null)
        {
            await (_next(context)).ConfigureAwait(false);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status409Conflict;
        context.Response.ContentType = "application/json";
        await (context.Response.WriteAsync(
            JsonSerializer.Serialize(
                new { success = false, errorCode = ErrorCode, errorMessage = Message(project.Status) },
                JsonOptions),
            context.RequestAborted)).ConfigureAwait(false);
    }

    /// <summary>
    /// The project when its status allows <paramref name="kind"/>. Kept as a translatable
    /// expression; <c>ProjectStatusWriteMiddlewareTests</c> checks it against
    /// <see cref="ProjectStatusExtensions.AllowsWrite"/> for every status.
    /// </summary>
    public static Expression<Func<Project, bool>> AllowedProject(GlobalUniqueId projectId, ProjectWriteKind kind) =>
        kind switch
        {
            ProjectWriteKind.Content => project => project.Id == projectId
                && project.Status == ProjectStatus.Active,
            ProjectWriteKind.Settings => project => project.Id == projectId
                && (project.Status == ProjectStatus.Planning || project.Status == ProjectStatus.Active),
            ProjectWriteKind.Membership => project => project.Id == projectId
                && project.Status != ProjectStatus.Archived,
            _ => project => project.Id == projectId,
        };

    public static string Message(ProjectStatus status) => status switch
    {
        ProjectStatus.Planning => "Initialize the project before adding content.",
        ProjectStatus.Concluded => "The project is concluded. Reopen it to make changes.",
        ProjectStatus.Archived => "The project is archived and read-only.",
        _ => "The project's status does not allow this change.",
    };
}

/// <summary>Project status write middleware extension methods.</summary>
public static class ProjectStatusWriteMiddlewareExtensions
{
    /// <summary>Adds the project status write check. Call this right after UseAuthorization().</summary>
    public static IApplicationBuilder UseProjectStatusWrites(this IApplicationBuilder app) =>
        app.UseMiddleware<ProjectStatusWriteMiddleware>();
}
