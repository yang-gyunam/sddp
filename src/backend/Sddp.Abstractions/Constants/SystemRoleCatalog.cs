using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Interfaces;

namespace Sddp.Abstractions.Constants;

/// <summary>
/// The system roles this installation seeds and can assign: the shared roles plus whatever the
/// registered <see cref="IRoleCatalogContributor"/>s add. <see cref="RoleType"/> names every role any
/// edition knows; a role outside the catalog has no row, so nobody can hold it.
/// </summary>
public sealed class SystemRoleCatalog
{
    /// <summary>Roles every edition seeds.</summary>
    public static IReadOnlyList<RoleType> SharedRoles { get; } =
    [
        RoleType.Admin,
        RoleType.ProductOwner,
        RoleType.DomainExpert,
        RoleType.Developer,
        RoleType.Reviewer,
        RoleType.QATester
    ];

    private readonly HashSet<RoleType> _roles;

    public SystemRoleCatalog(IEnumerable<IRoleCatalogContributor> contributors)
    {
        ArgumentNullException.ThrowIfNull(contributors);
        _roles = [.. SharedRoles, .. contributors.SelectMany(contributor => contributor.SystemRoles)];
        var unknown = _roles.Where(role => !Enum.IsDefined(role)).ToArray();
        if (unknown.Length > 0)
        {
            throw new ArgumentException($"Unknown system role: {string.Join(", ", unknown)}.", nameof(contributors));
        }

        Roles = _roles.Order().ToArray();
    }

    /// <summary>The catalog roles in enum order.</summary>
    public IReadOnlyCollection<RoleType> Roles { get; }

    public bool Contains(RoleType role) => _roles.Contains(role);
}
