namespace PSP.API.Application.Services;

public sealed class PspPaymentRequestConflictException(string message) : Exception(message) { }
