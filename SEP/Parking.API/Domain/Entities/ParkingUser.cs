using Microsoft.AspNetCore.Identity;

namespace Parking.API.Domain.Entities;

public sealed class ParkingUser : IdentityUser<Guid>
{
    public ParkingUser()
    {
        Id = Guid.NewGuid();
    }
}
