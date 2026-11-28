namespace Sddp.Abstractions.Enums;

/// <summary>
/// User role types. AIAgent exists only where an edition adds it to SystemRoleCatalog.
/// </summary>
public enum RoleType
{
    /// <summary>Product Owner - defines requirements and determines priorities</summary>
    ProductOwner = 0,

    /// <summary>Domain Expert - provides business logic and domain knowledge</summary>
    DomainExpert = 1,

    /// <summary>Developer - implements code and designs technical architecture</summary>
    Developer = 2,

    /// <summary>Reviewer - reviews specs and code</summary>
    Reviewer = 3,

    /// <summary>QA Tester - verifies quality and performs testing</summary>
    QATester = 4,

    /// <summary>Admin - manages the entire system</summary>
    Admin = 5,

    /// <summary>AI Agent - automated analysis and notifications (read-only)</summary>
    AIAgent = 6
}

/// <summary>
/// RoleType extension methods
/// </summary>
public static class RoleTypeExtensions
{
    /// <summary>
    /// Checks whether the role has permission to create specs
    /// </summary>
    public static bool CanCreateSpec(this RoleType role)
    {
        return role is RoleType.ProductOwner or RoleType.DomainExpert or RoleType.Developer;
    }

    /// <summary>
    /// Checks whether the role has permission to approve specs
    /// </summary>
    public static bool CanApproveSpec(this RoleType role)
    {
        return role is RoleType.ProductOwner or RoleType.Reviewer;
    }

    /// <summary>
    /// Checks whether the role has write permission (AI Agent is read-only)
    /// </summary>
    public static bool HasWritePermission(this RoleType role)
    {
        return role != RoleType.AIAgent;
    }
}
