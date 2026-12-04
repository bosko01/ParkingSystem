using System.Security.Claims;

namespace Parking.API.Security;

public static class ClaimsPrincipalExtensions
{
    public static bool TryGetParkingUserId(this ClaimsPrincipal principal, out Guid userId)
    {
        var identifier = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("sub");
        return Guid.TryParse(identifier, out userId) && userId != Guid.Empty;
    }
}
