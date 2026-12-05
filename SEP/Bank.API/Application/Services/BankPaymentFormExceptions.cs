namespace Bank.API.Application.Services;

public sealed class BankMerchantNotAllowedException()
    : Exception("Bankarski MERCHANT_ID nije ovlašćen.");

public sealed class BankPaymentFormNotFoundException()
    : Exception("Forma za plaćanje ne postoji ili nije dostupna.");

public sealed class BankPaymentFormExpiredException()
    : Exception("Rok bankarske forme je istekao.");

public sealed class BankCardFormValidationException(string message)
    : Exception(message);
