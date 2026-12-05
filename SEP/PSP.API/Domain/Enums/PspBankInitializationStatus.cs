namespace PSP.API.Domain.Enums;

/// <summary>Outcome of PSP's idempotent request to create the bank form.</summary>
public enum PspBankInitializationStatus
{
    NotStarted = 0,
    InProgress = 1,
    TemporarilyUnavailable = 2,
    Unknown = 3,
    Initialized = 4,
    Rejected = 5
}
