namespace Sddp.Abstractions.Exceptions;

public sealed class ProjectStorageUnavailableException(Exception cause) : SddpException(
    "PROJECT_STORAGE_UNAVAILABLE",
    "The project storage lock is unavailable. Retry after storage access is restored.",
    cause)
{
}
