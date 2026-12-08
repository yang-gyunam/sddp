using System.Security.Claims;
using Sddp.Abstractions.ValueObjects;

namespace Sddp.Api.Security;

internal static class SddpAuthenticationPrincipal
{
    internal const string TenantIdClaimType = "tenant_id";

    // JWT bearer authentication can map sub to NameIdentifier. Both carry the SDDP user ID.
    internal static string? GetUserIdClaim(ClaimsPrincipal? principal) =>
        principal?.FindFirst("sub")?.Value ?? principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    internal static bool TryGetUserId(ClaimsPrincipal? principal, out GlobalUniqueId userId) =>
        GlobalUniqueId.TryParse(GetUserIdClaim(principal), out userId);
}
