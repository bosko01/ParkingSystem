namespace Parking.API.Application.Services;

public sealed class ParkingOrderIdempotencyConflictException(string message) : Exception(message);
