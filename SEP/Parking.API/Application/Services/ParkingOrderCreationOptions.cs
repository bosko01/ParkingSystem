namespace Parking.API.Application.Services;

public sealed class ParkingOrderCreationOptions
{
    public int PaymentWindowMinutes { get; init; } = 10;
}
