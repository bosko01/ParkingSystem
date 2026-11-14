namespace Parking.API.Domain.Enums;

public enum ParkingOrderStatus
{
    PendingPayment = 1,
    Paid = 2,
    Applied = 3,
    Failed = 4,
    Expired = 5,
    RefundPending = 6,
    Refunded = 7
}
