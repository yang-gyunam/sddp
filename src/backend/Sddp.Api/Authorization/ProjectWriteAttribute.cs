using Sddp.Abstractions.Enums;

namespace Sddp.Api.Authorization;

/// <summary>
/// Declares what a write endpoint does to the project it is scoped to, so
/// <see cref="Middleware.ProjectStatusWriteMiddleware"/> can check it against the project's status.
///
/// Content is the default and is not declared: an endpoint without this attribute may write only
/// to an Active project. Declaring anything else loosens that, so the reason is required and
/// <c>ProjectWriteMetadataTests</c> keeps the full list of loosened endpoints under review.
/// An action-level declaration overrides one on its controller.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ProjectWriteAttribute : Attribute
{
    public ProjectWriteAttribute(ProjectWriteKind kind, string reason)
    {
        if (kind == ProjectWriteKind.Content)
        {
            throw new ArgumentException(
                "Content is the default for an undeclared write; remove the attribute instead.",
                nameof(kind));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Kind = kind;
        Reason = reason;
    }

    public ProjectWriteKind Kind { get; }

    public string Reason { get; }
}
