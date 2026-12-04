namespace Parking.API.Application.Models;

public sealed record ParkingZoneResponse(
    Guid Id,
    string Code,
    string Name,
    int MinimumDurationMinutes,
    int MaximumDurationMinutes,
    IReadOnlyList<ParkingTariffResponse> Tariffs);

public sealed record ParkingTariffResponse(
    Guid Id,
    Guid ZoneId,
    string Code,
    string Name,
    long PricePerMinuteMinor,
    string Currency,
    int MinimumDurationMinutes,
    int MaximumDurationMinutes);

public sealed record ParkingVehicleResponse(
    Guid Id,
    string LicensePlate,
    DateTimeOffset CreatedAtUtc);

public sealed record ParkingOrderResponse(
    Guid Id,
    Guid VehicleId,
    Guid ZoneId,
    Guid TariffId,
    int DurationMinutes,
    long AmountMinor,
    string Currency,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset PaymentExpiresAtUtc);

public sealed record CreateParkingVehicleRequest(string LicensePlate);

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(
    System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateParkingOrderRequest(
    Guid VehicleId,
    Guid ZoneId,
    Guid TariffId,
    int DurationMinutes);

public sealed record CreateParkingOrderResult(ParkingOrderResponse Order, bool WasCreated);
