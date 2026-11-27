using Parking.API.Domain.Entities;
using Parking.API.Domain.Enums;

namespace Parking.API.Tests;

public sealed class ParkingOrderTests
{
    private static readonly DateTimeOffset CreatedAt =
        new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset PaymentExpiresAt = CreatedAt.AddMinutes(15);
    private static readonly DateTimeOffset PaymentBeforeDeadline = CreatedAt.AddMinutes(5);

    [Fact]
    public void Create_InitialOrder_StartsPendingPayment()
    {
        var order = CreateOrder();

        Assert.Equal(ParkingOrderKind.Initial, order.Kind);
        Assert.Equal(ParkingOrderStatus.PendingPayment, order.Status);
        Assert.Null(order.TargetSessionId);
        Assert.Null(order.SourceSessionExpiresAtUtc);
        Assert.Null(order.AppliedAtUtc);
    }

    [Fact]
    public void Create_ExtensionOrder_StoresTargetAndSourceExpiry()
    {
        var sourceExpiry = CreatedAt.AddHours(1);
        var targetSessionId = Guid.NewGuid();

        var order = CreateOrder(
            kind: ParkingOrderKind.Extension,
            targetSessionId: targetSessionId,
            sourceSessionExpiresAtUtc: sourceExpiry);

        Assert.Equal(ParkingOrderKind.Extension, order.Kind);
        Assert.Equal(targetSessionId, order.TargetSessionId);
        Assert.Equal(sourceExpiry, order.SourceSessionExpiresAtUtc);
        Assert.Equal(ParkingOrderStatus.PendingPayment, order.Status);
    }

    [Fact]
    public void Create_RejectsEmptyRequiredIdentifier()
    {
        Assert.Throws<ArgumentException>(() => CreateOrder(userId: Guid.Empty));
    }

    [Fact]
    public void Create_RejectsEmptyOptionalLocationIdentifier()
    {
        Assert.Throws<ArgumentException>(() => CreateOrder(locationId: Guid.Empty));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_RejectsNonPositiveAmount(long amountMinor)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateOrder(amountMinor: amountMinor));
    }

    [Fact]
    public void Create_RejectsNonPositiveDuration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateOrder(durationMinutes: 0));
    }

    [Fact]
    public void Create_ExtensionOrder_RequiresTargetSession()
    {
        Assert.Throws<ArgumentException>(() => CreateOrder(kind: ParkingOrderKind.Extension));
    }

    [Fact]
    public void MarkPaid_ThenMarkApplied_ChangesStatusAndRecordsUtcTime()
    {
        var order = CreateOrder();
        var appliedAt = CreatedAt.AddHours(1).ToOffset(TimeSpan.FromHours(2));

        order.MarkPaid(PaymentBeforeDeadline);
        order.MarkApplied(appliedAt);

        Assert.Equal(ParkingOrderStatus.Applied, order.Status);
        Assert.Equal(appliedAt.ToUniversalTime(), order.AppliedAtUtc);
    }

    [Fact]
    public void MarkPaid_RepeatedWhilePaid_IsIdempotent()
    {
        var order = CreateOrder();

        order.MarkPaid(PaymentBeforeDeadline);
        order.MarkPaid(PaymentBeforeDeadline);

        Assert.Equal(ParkingOrderStatus.Paid, order.Status);
        Assert.Null(order.AppliedAtUtc);
    }

    [Fact]
    public void MarkApplied_RejectsPendingOrder()
    {
        var order = CreateOrder();

        Assert.Throws<InvalidOperationException>(() => order.MarkApplied(CreatedAt));
        Assert.Equal(ParkingOrderStatus.PendingPayment, order.Status);
    }

    [Fact]
    public void MarkFailed_ThenMarkApplied_IsRejected()
    {
        var order = CreateOrder();
        order.MarkFailed();

        Assert.Throws<InvalidOperationException>(() => order.MarkApplied(CreatedAt));
        Assert.Equal(ParkingOrderStatus.Failed, order.Status);
    }

    [Fact]
    public void MarkFailed_CannotBeAppliedAfterPayment()
    {
        var order = CreateOrder();
        order.MarkPaid(PaymentBeforeDeadline);

        Assert.Throws<InvalidOperationException>(order.MarkFailed);
        Assert.Equal(ParkingOrderStatus.Paid, order.Status);
    }

    [Fact]
    public void MarkPaid_AfterApplied_DoesNotReactivateOrChangeAppliedAt()
    {
        var order = CreateOrder();
        var appliedAt = CreatedAt.AddMinutes(20);
        order.MarkPaid(PaymentBeforeDeadline);
        order.MarkApplied(appliedAt);

        order.MarkPaid(PaymentBeforeDeadline);

        Assert.Equal(ParkingOrderStatus.Applied, order.Status);
        Assert.Equal(appliedAt, order.AppliedAtUtc);
    }

    [Fact]
    public void MarkPaid_AfterRefundPending_DoesNotChangeStatus()
    {
        var order = CreateOrder();
        order.MarkPaid(PaymentBeforeDeadline);
        order.RequestRefund();

        order.MarkPaid(PaymentBeforeDeadline);

        Assert.Equal(ParkingOrderStatus.RefundPending, order.Status);
    }

    [Fact]
    public void RefundPending_CanBeMarkedRefunded_AndRepeatedCallIsSafe()
    {
        var order = CreateOrder();
        order.MarkPaid(PaymentBeforeDeadline);
        order.RequestRefund();

        order.MarkRefunded();
        order.MarkRefunded();

        Assert.Equal(ParkingOrderStatus.Refunded, order.Status);
    }

    [Fact]
    public void MarkPaid_AfterRefunded_DoesNotReactivateOrder()
    {
        var order = CreateOrder();
        order.MarkPaid(PaymentExpiresAt.AddTicks(1));
        order.RequestRefund();
        order.MarkRefunded();

        order.MarkPaid(PaymentExpiresAt.AddTicks(1));

        Assert.Equal(ParkingOrderStatus.Refunded, order.Status);
    }

    [Fact]
    public void MarkExpiredThenMarkPaid_RoutesLatePaymentToRefundPending()
    {
        var order = CreateOrder();
        order.MarkExpired(PaymentExpiresAt.AddTicks(1));

        order.MarkPaid(PaymentExpiresAt.AddTicks(1));

        Assert.Equal(ParkingOrderStatus.RefundPending, order.Status);
        Assert.Null(order.AppliedAtUtc);
    }

    [Fact]
    public void MarkExpired_BeforePaymentDeadline_IsRejected()
    {
        var order = CreateOrder();

        Assert.Throws<InvalidOperationException>(
            () => order.MarkExpired(PaymentExpiresAt.AddTicks(-1)));

        Assert.Equal(ParkingOrderStatus.PendingPayment, order.Status);
    }

    [Fact]
    public void MarkExpired_AtPaymentDeadline_IsAllowed()
    {
        var order = CreateOrder();

        order.MarkExpired(PaymentExpiresAt);

        Assert.Equal(ParkingOrderStatus.Expired, order.Status);
    }

    [Fact]
    public void MarkPaid_BeforePaymentDeadline_SetsPaid()
    {
        var order = CreateOrder();

        order.MarkPaid(PaymentBeforeDeadline);

        Assert.Equal(ParkingOrderStatus.Paid, order.Status);
    }

    [Fact]
    public void MarkPaid_AtPaymentDeadline_SetsRefundPending()
    {
        var order = CreateOrder();

        order.MarkPaid(PaymentExpiresAt);

        Assert.Equal(ParkingOrderStatus.RefundPending, order.Status);
        Assert.Null(order.AppliedAtUtc);
    }

    [Fact]
    public void MarkPaid_AfterDeadlineWhilePending_SetsRefundPending()
    {
        var order = CreateOrder();

        order.MarkPaid(PaymentExpiresAt.AddTicks(1));

        Assert.Equal(ParkingOrderStatus.RefundPending, order.Status);
        Assert.Null(order.AppliedAtUtc);
    }

    [Fact]
    public void MarkPaid_ProviderPaidBeforeDeadline_StaysPaidWhenWebhookIsReceivedLater()
    {
        var order = CreateOrder();
        var webhookReceivedAt = PaymentExpiresAt.AddHours(1);

        // Pass the provider's payment time, not the later webhook receipt time.
        order.MarkPaid(PaymentBeforeDeadline);

        Assert.True(webhookReceivedAt > PaymentExpiresAt);
        Assert.Equal(ParkingOrderStatus.Paid, order.Status);
    }

    [Fact]
    public void MarkPaid_RepeatedAfterApplication_DoesNotChangeAppliedService()
    {
        var order = CreateOrder();
        var appliedAt = PaymentExpiresAt.AddMinutes(1);
        order.MarkPaid(PaymentBeforeDeadline);
        order.MarkApplied(appliedAt);

        order.MarkPaid(PaymentExpiresAt.AddMinutes(1));

        Assert.Equal(ParkingOrderStatus.Applied, order.Status);
        Assert.Equal(appliedAt, order.AppliedAtUtc);
    }

    private static ParkingOrder CreateOrder(
        Guid? userId = null,
        Guid? locationId = null,
        ParkingOrderKind kind = ParkingOrderKind.Initial,
        Guid? targetSessionId = null,
        DateTimeOffset? sourceSessionExpiresAtUtc = null,
        int durationMinutes = 60,
        long amountMinor = 1000) =>
        ParkingOrder.Create(
            userId: userId ?? Guid.NewGuid(),
            vehicleId: Guid.NewGuid(),
            zoneId: Guid.NewGuid(),
            locationId: locationId,
            tariffId: Guid.NewGuid(),
            kind: kind,
            targetSessionId: targetSessionId,
            durationMinutes: durationMinutes,
            amountMinor: amountMinor,
            currency: "RSD",
            idempotencyKey: Guid.NewGuid().ToString("N"),
            createdAtUtc: CreatedAt,
            paymentExpiresAtUtc: PaymentExpiresAt,
            sourceSessionExpiresAtUtc: sourceSessionExpiresAtUtc);
}

public sealed class ParkingSessionTests
{
    private static readonly DateTimeOffset StartsAt =
        new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateFromPaidOrder_CreatesActiveSession()
    {
        var order = CreateInitialOrder();
        order.MarkPaid(StartsAt.AddMinutes(1));

        var session = ParkingSession.CreateFromPaidOrder(order, StartsAt);

        Assert.Equal(ParkingSessionStatus.Active, session.Status);
        Assert.Equal(order.Id, session.InitialOrderId);
        Assert.Equal(order.UserId, session.UserId);
        Assert.Equal(order.VehicleId, session.VehicleId);
        Assert.Equal(StartsAt.AddMinutes(order.DurationMinutes), session.ExpiresAtUtc);
        Assert.Equal(0, session.ExtensionCount);
    }

    [Fact]
    public void CreateFromPaidOrder_RejectsUnpaidOrder()
    {
        var order = CreateInitialOrder();

        Assert.Throws<InvalidOperationException>(
            () => ParkingSession.CreateFromPaidOrder(order, StartsAt));
    }

    [Fact]
    public void CreateFromPaidOrder_RejectsExtensionOrder()
    {
        var order = ParkingOrder.Create(
            userId: Guid.NewGuid(),
            vehicleId: Guid.NewGuid(),
            zoneId: Guid.NewGuid(),
            locationId: null,
            tariffId: Guid.NewGuid(),
            kind: ParkingOrderKind.Extension,
            targetSessionId: Guid.NewGuid(),
            durationMinutes: 30,
            amountMinor: 500,
            currency: "RSD",
            idempotencyKey: Guid.NewGuid().ToString("N"),
            createdAtUtc: StartsAt,
            paymentExpiresAtUtc: StartsAt.AddMinutes(15),
            sourceSessionExpiresAtUtc: StartsAt.AddHours(1));
        order.MarkPaid(StartsAt.AddMinutes(1));

        Assert.Throws<ArgumentException>(
            () => ParkingSession.CreateFromPaidOrder(order, StartsAt));
    }

    [Fact]
    public void CreateFromPaidOrder_RejectsEmptySessionIdentifier()
    {
        var order = CreateInitialOrder();
        order.MarkPaid(StartsAt.AddMinutes(1));

        Assert.Throws<ArgumentException>(
            () => ParkingSession.CreateFromPaidOrder(order, StartsAt, Guid.Empty));
    }

    [Fact]
    public void Extend_ActiveSession_IncreasesExpiryAndCountOnce()
    {
        var session = CreateSession();
        var originalExpiry = session.ExpiresAtUtc;

        session.Extend(
            extensionDuration: TimeSpan.FromMinutes(30),
            businessTimeUtc: StartsAt.AddMinutes(10),
            maximumExtensionCount: 2,
            maximumTotalDuration: TimeSpan.FromHours(3));

        Assert.Equal(originalExpiry.AddMinutes(30), session.ExpiresAtUtc);
        Assert.Equal(1, session.ExtensionCount);
    }

    [Fact]
    public void Extend_ExpiredSession_IsRejected()
    {
        var session = CreateSession();
        session.Expire(session.ExpiresAtUtc);

        Assert.Throws<InvalidOperationException>(() => session.Extend(
            TimeSpan.FromMinutes(10),
            session.ExpiresAtUtc,
            maximumExtensionCount: 2,
            maximumTotalDuration: TimeSpan.FromHours(3)));
    }

    [Fact]
    public void Extend_ExceedingMaximumExtensionCount_IsRejected()
    {
        var session = CreateSession();
        session.Extend(
            TimeSpan.FromMinutes(10), StartsAt, maximumExtensionCount: 1,
            maximumTotalDuration: TimeSpan.FromHours(3));
        var expiryAfterFirstExtension = session.ExpiresAtUtc;

        Assert.Throws<InvalidOperationException>(() => session.Extend(
            TimeSpan.FromMinutes(10), StartsAt, maximumExtensionCount: 1,
            maximumTotalDuration: TimeSpan.FromHours(3)));

        Assert.Equal(expiryAfterFirstExtension, session.ExpiresAtUtc);
        Assert.Equal(1, session.ExtensionCount);
    }

    [Fact]
    public void Extend_ExceedingMaximumTotalDuration_IsRejected()
    {
        var session = CreateSession(durationMinutes: 60);

        Assert.Throws<InvalidOperationException>(() => session.Extend(
            TimeSpan.FromMinutes(1), StartsAt, maximumExtensionCount: 2,
            maximumTotalDuration: TimeSpan.FromMinutes(60)));

        Assert.Equal(StartsAt.AddMinutes(60), session.ExpiresAtUtc);
        Assert.Equal(0, session.ExtensionCount);
    }

    [Fact]
    public void IsActiveAt_AtExpiryBoundary_ReturnsFalse()
    {
        var session = CreateSession();

        Assert.True(session.IsActiveAt(session.ExpiresAtUtc.AddTicks(-1)));
        Assert.False(session.IsActiveAt(session.ExpiresAtUtc));
    }

    private static ParkingOrder CreateInitialOrder(int durationMinutes = 60) =>
        ParkingOrder.Create(
            userId: Guid.NewGuid(),
            vehicleId: Guid.NewGuid(),
            zoneId: Guid.NewGuid(),
            locationId: null,
            tariffId: Guid.NewGuid(),
            kind: ParkingOrderKind.Initial,
            targetSessionId: null,
            durationMinutes: durationMinutes,
            amountMinor: 1000,
            currency: "RSD",
            idempotencyKey: Guid.NewGuid().ToString("N"),
            createdAtUtc: StartsAt,
            paymentExpiresAtUtc: StartsAt.AddMinutes(15));

    private static ParkingSession CreateSession(int durationMinutes = 60)
    {
        var order = CreateInitialOrder(durationMinutes);
        order.MarkPaid(StartsAt.AddMinutes(1));
        return ParkingSession.CreateFromPaidOrder(order, StartsAt);
    }
}
