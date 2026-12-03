using Sddp.Abstractions.ValueObjects;

namespace Sddp.Abstractions.Interfaces;

/// <summary>Coordinates access to project files across API instances sharing one volume.</summary>
public interface IProjectStorageLock
{
    Task<IAsyncDisposable?> AcquireAsync(GlobalUniqueId projectId, string resource, CancellationToken cancellationToken);
}
