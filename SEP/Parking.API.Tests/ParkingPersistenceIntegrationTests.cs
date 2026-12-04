using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Parking.API.Application.Services;
using Parking.API.Domain.Entities;
using Parking.API.Domain.Enums;
using Parking.API.Infrastructure.Persistence;

namespace Parking.API.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ParkingSqlServerCollection : ICollectionFixture<ParkingSqlServerFixture>
{
    public const string Name = "Parking SQL Server integration";
}

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable(ParkingSqlServerFixture.ConnectionStringVariable)))
        {
            Skip = $"Requires an isolated SQL Server test database in " +
                   $"{ParkingSqlServerFixture.ConnectionStringVariable}.";
        }
    }
}

public sealed class ParkingSqlServerFixture : IAsyncLifetime
{
    public const string ConnectionStringVariable = "SEP_PARKING_TEST_CONNECTION_STRING";

    public string? ConnectionString { get; private set; }

    public async Task InitializeAsync()
    {
        ConnectionString = Environment.GetEnvironmentVariable(ConnectionStringVariable);
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return;
        }

        var connectionString = new SqlConnectionStringBuilder(ConnectionString);
        if (!string.Equals(connectionString.DataSource, @"localhost\SQLEXPRESS", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(connectionString.InitialCatalog, "SEP_Parking_Test", StringComparison.OrdinalIgnoreCase) ||
            !connectionString.IntegratedSecurity ||
            !string.IsNullOrEmpty(connectionString.UserID) ||
            !string.IsNullOrEmpty(connectionString.Password))
        {
            throw new InvalidOperationException(
                "SEP_PARKING_TEST_CONNECTION_STRING must use localhost\\SQLEXPRESS, SEP_Parking_Test, and Windows Integrated Security. Development database connections are not allowed.");
        }

        await using var dbContext = CreateContext();
        await dbContext.Database.MigrateAsync();
    }

    public ParkingDbContext CreateContext(DbCommandInterceptor? interceptor = null)
    {
        var connectionString = ConnectionString
            ?? throw new InvalidOperationException(
                $"Set {ConnectionStringVariable} to an isolated SQL Server test database.");

        var options = new DbContextOptionsBuilder<ParkingDbContext>()
            .UseSqlServer(connectionString, sqlServer => sqlServer.MaxBatchSize(1))
            .AddInterceptors(interceptor is null ? [] : [interceptor])
            .Options;

        return new ParkingDbContext(options);
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

[Collection(ParkingSqlServerCollection.Name)]
public sealed class ParkingPersistenceIntegrationTests(ParkingSqlServerFixture fixture)
{
    [SqlServerFact]
    public async Task Activation_PersistsOrderAndSessionTogether()
    {
        var orderId = await AddOrderAsync(ParkingOrderStatus.Paid);

        await using (var dbContext = fixture.CreateContext())
        {
            var service = new ParkingSessionActivationService(dbContext);
            await service.ActivateAsync(orderId, DateTimeOffset.UtcNow);
        }

        await using var verificationContext = fixture.CreateContext();
        var savedOrder = await verificationContext.ParkingOrders.SingleAsync(order => order.Id == orderId);
        var savedSession = await verificationContext.ParkingSessions
            .SingleAsync(session => session.InitialOrderId == orderId);

        Assert.Equal(ParkingOrderStatus.Applied, savedOrder.Status);
        Assert.Equal(ParkingSessionStatus.Active, savedSession.Status);
        Assert.Equal(8, savedSession.RowVersion.Length);
    }

    [SqlServerFact]
    public async Task Activation_RejectsUnpaidOrder()
    {
        var orderId = await AddOrderAsync(ParkingOrderStatus.PendingPayment);

        await using (var dbContext = fixture.CreateContext())
        {
            var service = new ParkingSessionActivationService(dbContext);
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ActivateAsync(orderId, DateTimeOffset.UtcNow));
        }

        await using var verificationContext = fixture.CreateContext();
        var savedOrder = await verificationContext.ParkingOrders.SingleAsync(order => order.Id == orderId);
        Assert.Equal(ParkingOrderStatus.PendingPayment, savedOrder.Status);
        Assert.False(await verificationContext.ParkingSessions.AnyAsync(
            session => session.InitialOrderId == orderId));
    }

    [SqlServerFact]
    public async Task Activation_RepeatedRequest_ReturnsExistingSession()
    {
        var orderId = await AddOrderAsync(ParkingOrderStatus.Paid);
        var activatedAt = DateTimeOffset.UtcNow;
        var first = await ActivateInNewContextAsync(orderId, activatedAt);
        var second = await ActivateInNewContextAsync(orderId, activatedAt.AddMinutes(1));

        Assert.Equal(first.Id, second.Id);

        await using var dbContext = fixture.CreateContext();
        Assert.Equal(1, await dbContext.ParkingSessions.CountAsync(
            session => session.InitialOrderId == orderId));
    }

    [SqlServerFact]
    public async Task Activation_ConcurrentRequests_CreateOneSession()
    {
        var orderId = await AddOrderAsync(ParkingOrderStatus.Paid);
        var activatedAt = DateTimeOffset.UtcNow;

        var results = await Task.WhenAll(
            ActivateInNewContextAsync(orderId, activatedAt),
            ActivateInNewContextAsync(orderId, activatedAt));

        Assert.Equal(results[0].Id, results[1].Id);
        await using var dbContext = fixture.CreateContext();
        Assert.Equal(1, await dbContext.ParkingSessions.CountAsync(
            session => session.InitialOrderId == orderId));
    }

    [SqlServerFact]
    public async Task Activation_FailureAfterOrderUpdate_RollsBackBothChanges()
    {
        var orderId = await AddOrderAsync(ParkingOrderStatus.Paid);
        var interceptor = new FailOnSessionInsertInterceptor();

        await using (var dbContext = fixture.CreateContext(interceptor))
        {
            var service = new ParkingSessionActivationService(dbContext);
            await Assert.ThrowsAnyAsync<Exception>(
                () => service.ActivateAsync(orderId, DateTimeOffset.UtcNow));
        }

        Assert.True(interceptor.OrderUpdateCompleted);
        Assert.True(interceptor.SessionInsertRejected);

        await using var verificationContext = fixture.CreateContext();
        var savedOrder = await verificationContext.ParkingOrders.SingleAsync(order => order.Id == orderId);
        Assert.Equal(ParkingOrderStatus.Paid, savedOrder.Status);
        Assert.False(await verificationContext.ParkingSessions.AnyAsync(
            session => session.InitialOrderId == orderId));
    }

    [SqlServerFact]
    public async Task InitialOrderIdUniqueIndex_RejectsSecondSession()
    {
        var firstOrder = CreateOrder(ParkingOrderStatus.Paid);
        var secondOrder = CreateOrder(ParkingOrderStatus.Paid);
        var activationTime = DateTimeOffset.UtcNow;
        var firstSession = ParkingSession.CreateFromPaidOrder(firstOrder, activationTime);
        var secondSession = ParkingSession.CreateFromPaidOrder(secondOrder, activationTime);
        firstOrder.MarkApplied(activationTime);
        secondOrder.MarkApplied(activationTime);

        await using var dbContext = fixture.CreateContext();
        dbContext.AddRange(firstOrder, secondOrder, firstSession, secondSession);
        await dbContext.SaveChangesAsync();

        dbContext.Entry(secondSession)
            .Property(session => session.InitialOrderId)
            .CurrentValue = firstOrder.Id;

        await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync());
    }

    [SqlServerFact]
    public async Task UserScopedIdempotencyIndex_RejectsDuplicateKeyForSameUser()
    {
        var userId = Guid.NewGuid();
        var idempotencyKey = Guid.NewGuid().ToString("N");
        var firstOrder = CreateOrder(ParkingOrderStatus.PendingPayment, userId, idempotencyKey);
        var duplicateOrder = CreateOrder(ParkingOrderStatus.PendingPayment, userId, idempotencyKey);

        await using var dbContext = fixture.CreateContext();
        dbContext.AddRange(firstOrder, duplicateOrder);

        await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync());
    }

    [SqlServerFact]
    public async Task RowVersion_RejectsStaleConcurrentUpdate()
    {
        var orderId = await AddOrderAsync(ParkingOrderStatus.Paid);
        var session = await ActivateInNewContextAsync(orderId, DateTimeOffset.UtcNow);

        await using var firstContext = fixture.CreateContext();
        await using var secondContext = fixture.CreateContext();
        var firstCopy = await firstContext.ParkingSessions.SingleAsync(item => item.Id == session.Id);
        var staleCopy = await secondContext.ParkingSessions.SingleAsync(item => item.Id == session.Id);

        firstCopy.Expire(firstCopy.ExpiresAtUtc);
        await firstContext.SaveChangesAsync();

        staleCopy.Expire(staleCopy.ExpiresAtUtc);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => secondContext.SaveChangesAsync());
    }

    private async Task<Guid> AddOrderAsync(ParkingOrderStatus status)
    {
        var order = CreateOrder(status);
        await using var dbContext = fixture.CreateContext();
        dbContext.ParkingOrders.Add(order);
        await dbContext.SaveChangesAsync();
        return order.Id;
    }

    private async Task<ParkingSession> ActivateInNewContextAsync(
        Guid orderId,
        DateTimeOffset activatedAtUtc)
    {
        await using var dbContext = fixture.CreateContext();
        var service = new ParkingSessionActivationService(dbContext);
        return await service.ActivateAsync(orderId, activatedAtUtc);
    }

    private static ParkingOrder CreateOrder(
        ParkingOrderStatus status,
        Guid? userId = null,
        string? idempotencyKey = null)
    {
        var now = DateTimeOffset.UtcNow;
        var order = ParkingOrder.Create(
            userId: userId ?? Guid.NewGuid(),
            vehicleId: Guid.NewGuid(),
            zoneId: Guid.NewGuid(),
            locationId: null,
            tariffId: Guid.NewGuid(),
            kind: ParkingOrderKind.Initial,
            targetSessionId: null,
            durationMinutes: 60,
            amountMinor: 250,
            currency: "RSD",
            idempotencyKey: idempotencyKey ?? Guid.NewGuid().ToString("N"),
            createdAtUtc: now.AddMinutes(-1),
            paymentExpiresAtUtc: now.AddHours(1));

        if (status == ParkingOrderStatus.Paid)
        {
            order.MarkPaid(now);
        }

        return order;
    }

    private sealed class FailOnSessionInsertInterceptor : DbCommandInterceptor
    {
        public bool OrderUpdateCompleted { get; private set; }
        public bool SessionInsertRejected { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDATE [parking].[ParkingOrders]", StringComparison.OrdinalIgnoreCase))
            {
                OrderUpdateCompleted = true;
            }

            return base.NonQueryExecutedAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDATE [parking].[ParkingOrders]", StringComparison.OrdinalIgnoreCase))
            {
                OrderUpdateCompleted = true;
            }

            return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (OrderUpdateCompleted &&
                command.CommandText.Contains("INSERT INTO [parking].[ParkingSessions]", StringComparison.OrdinalIgnoreCase))
            {
                SessionInsertRejected = true;
                throw new InvalidOperationException("Intentional test failure before session insert.");
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
