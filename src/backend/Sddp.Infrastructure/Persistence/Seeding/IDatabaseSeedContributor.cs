using Sddp.Infrastructure.Persistence.Contexts;

namespace Sddp.Infrastructure.Persistence.Seeding;

/// <summary>
/// Seeds data an edition adds to the development seed, after the shared roles and the administrator
/// exist. The Free edition registers none. Implementations must be idempotent: the seed runs at every
/// development start.
/// </summary>
public interface IDatabaseSeedContributor
{
    Task SeedAsync(SddpDbContext context, CancellationToken cancellationToken = default);
}
