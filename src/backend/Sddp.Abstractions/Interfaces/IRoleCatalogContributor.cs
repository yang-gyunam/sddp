using Sddp.Abstractions.Enums;

namespace Sddp.Abstractions.Interfaces;

/// <summary>
/// Adds system roles to <see cref="Constants.SystemRoleCatalog"/> beyond the shared set. An edition that
/// ships an extra role registers one contributor; the Free edition registers none.
/// </summary>
public interface IRoleCatalogContributor
{
    IEnumerable<RoleType> SystemRoles { get; }
}
