namespace Parking.API.Application.Models;

public sealed record ParkingCheckoutResponse(
    Guid ParkingOrderId,
    Guid PspTransactionId,
    string PspStatus,
    string? CheckoutUrl,
    bool IsReplay);

public sealed record ParkingCheckoutResult(
    Guid ParkingOrderId,
    Guid PspTransactionId,
    string PspStatus,
    string? CheckoutUrl,
    bool IsReplay);
