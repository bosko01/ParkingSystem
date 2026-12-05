namespace Parking.API.Domain.Enums;

/// <summary>Local record of the PSP transaction initialization handshake.</summary>
public enum PspInitializationStatus
{
    NotStarted = 0,
    InProgress = 1,
    TemporarilyUnavailable = 2,
    Unknown = 3,
    Initialized = 4,
    Rejected = 5
}
