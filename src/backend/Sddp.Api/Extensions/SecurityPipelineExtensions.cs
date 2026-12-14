using Sddp.Api.Middleware;

namespace Sddp.Api.Extensions;

/// <summary>
/// Defines the security-sensitive middleware order shared by the internal and public hosts.
/// </summary>
public static partial class SecurityPipelineExtensions
{
    /// <summary>
    /// Adds routing and the complete authentication, scope and authorization chain.
    /// </summary>
    /// <remarks>
    /// Routing must run first so endpoint metadata and route values are available to CORS, rate
    /// limiting and resource-scope resolution. Resource scope must run after tenant context and
    /// before membership/authorization so the owning project, rather than a caller-selected
    /// header, is authoritative for every downstream decision.
    /// </remarks>
    public static WebApplication UseSddpSecurityPipeline(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseRouting();
        app.UseHttpsRedirection();
        app.UseCors("DefaultPolicy");
        app.UseMiddleware<Sddp.Api.Security.LoginIpLimitMiddleware>();
        app.UseRateLimiter();
        UseEditionAuthenticationFailureHandler(app);
        app.UseAuthentication();
        UseEditionAuthenticationChecks(app);
        app.UseMiddleware<RouteIdentifierMiddleware>();
        app.UseTenantContext();
        app.UseResourceScope();
        app.UseProjectMembership();
        app.UseAuthorization();
        app.UseProjectStatusWrites();
        app.UseMiddleware<SensitiveReadMiddleware>();

        return app;
    }

    static partial void UseEditionAuthenticationFailureHandler(WebApplication app);
    static partial void UseEditionAuthenticationChecks(WebApplication app);
}
