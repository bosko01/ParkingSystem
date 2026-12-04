using Microsoft.Extensions.Options;
using PSP.API.Application.Options;
using PSP.API.Application.Services;
using PSP.API.Domain.Entities;
using PSP.API.Domain.Enums;

namespace PSP.API.Tests;

public sealed class PspPaymentDomainTests
{
    private static readonly DateTimeOffset CreatedAt = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void MarkExpired_BeforeDeadline_DoesNotChangePendingStatus()
    {
        var payment = CreatePayment();

        var changed = payment.MarkExpired(CreatedAt.AddMinutes(9));

        Assert.False(changed);
        Assert.Equal(PspPaymentStatus.Pending, payment.Status);
    }

    [Fact]
    public void MarkExpired_AtDeadline_ChangesStatusOnce()
    {
        var payment = CreatePayment();

        Assert.True(payment.MarkExpired(CreatedAt.AddMinutes(10)));
        Assert.False(payment.MarkExpired(CreatedAt.AddMinutes(11)));
        Assert.Equal(PspPaymentStatus.Expired, payment.Status);
    }

    [Fact]
    public void CheckoutToken_IsOpaqueStableAndOnlyItsHashIsPersisted()
    {
        var service = new CheckoutTokenService(Options.Create(new PspOptions
        {
            CheckoutTokenSigningKey = new string('k', 40)
        }));
        var merchantId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();

        var first = service.CreateToken(merchantId, paymentId);
        var repeated = service.CreateToken(merchantId, paymentId);

        Assert.Equal(first, repeated);
        Assert.Equal(43, first.Length);
        Assert.True(service.IsWellFormed(first));
        Assert.NotEqual(first, service.HashToken(first));
        Assert.False(service.IsWellFormed("invalid-token"));
    }

    private static PspPayment CreatePayment() => PspPayment.Create(
        Merchant.DevelopmentParkingMerchantId,
        "test-order-1",
        30_000,
        "RSD",
        CreatedAt,
        CreatedAt,
        CreatedAt.AddMinutes(10),
        new string('a', 64),
        new string('b', 64),
        "https://parking.example/success",
        "https://parking.example/failed",
        "https://parking.example/error");
}
