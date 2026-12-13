using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Services;

namespace Supermarket.Tests.Orders;

public sealed class OrderServiceTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task UnauthenticatedUserIsRejectedBeforeRepositoryCalls()
    {
        var repository = new FakeOrderRepository();
        var service = new OrderService(repository, new UserSession());

        await Xunit.Assert.ThrowsAsync<OrderAuthorizationException>(() =>
            service.GetAllOrdersAsync(cancellationToken: Xunit.TestContext.Current.CancellationToken));
        await Xunit.Assert.ThrowsAsync<OrderAuthorizationException>(() =>
            service.GetMyOrdersAsync(cancellationToken: Xunit.TestContext.Current.CancellationToken));
        await Xunit.Assert.ThrowsAsync<OrderAuthorizationException>(() =>
            service.GetOrderDetailAsync(1, Xunit.TestContext.Current.CancellationToken));
        await Xunit.Assert.ThrowsAsync<OrderAuthorizationException>(() =>
            service.AdvanceStatusAsync(1, OrderStatus.Confirmed, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, repository.SearchCallCount);
        Xunit.Assert.Equal(0, repository.GetByUserIdCallCount);
        Xunit.Assert.Equal(0, repository.GetDetailCallCount);
        Xunit.Assert.Equal(0, repository.UpdateStatusCallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CustomerCannotCallAdminOperations()
    {
        var repository = new FakeOrderRepository();
        var service = CreateService(repository, UserRole.Customer, userId: 12);

        await Xunit.Assert.ThrowsAsync<OrderAuthorizationException>(() =>
            service.GetAllOrdersAsync(cancellationToken: Xunit.TestContext.Current.CancellationToken));
        await Xunit.Assert.ThrowsAsync<OrderAuthorizationException>(() =>
            service.AdvanceStatusAsync(10, OrderStatus.Confirmed, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, repository.SearchCallCount);
        Xunit.Assert.Equal(0, repository.GetDetailCallCount);
        Xunit.Assert.Equal(0, repository.UpdateStatusCallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task AdminCannotCallCustomerHistoryOperation()
    {
        var repository = new FakeOrderRepository();
        var service = CreateService(repository, UserRole.Admin, userId: 1);

        await Xunit.Assert.ThrowsAsync<OrderAuthorizationException>(() =>
            service.GetMyOrdersAsync(cancellationToken: Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, repository.GetByUserIdCallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task AdminGetAllOrdersNormalizesNullAndWhitespaceCriteria()
    {
        var repository = new FakeOrderRepository();
        var service = CreateService(repository, UserRole.Admin, userId: 1);

        await service.GetAllOrdersAsync(null, Xunit.TestContext.Current.CancellationToken);
        Xunit.Assert.Equal(new OrderSearchCriteria(), repository.LastSearchCriteria);

        await service.GetAllOrdersAsync(new OrderSearchCriteria("  105  ", OrderStatus.Pending),
            Xunit.TestContext.Current.CancellationToken);
        Xunit.Assert.Equal(new OrderSearchCriteria("105", OrderStatus.Pending), repository.LastSearchCriteria);
        Xunit.Assert.Equal(2, repository.SearchCallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CustomerGetMyOrdersUsesSessionUserIdAndNormalizesCriteria()
    {
        var repository = new FakeOrderRepository();
        repository.SeedOrder(CreateOrder(orderId: 21, userId: 44, OrderStatus.Pending));
        repository.SeedOrder(CreateOrder(orderId: 22, userId: 99, OrderStatus.Confirmed));
        var service = CreateService(repository, UserRole.Customer, userId: 44);

        var result = await service.GetMyOrdersAsync(new OrderSearchCriteria("   "),
            Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(1, repository.GetByUserIdCallCount);
        Xunit.Assert.Equal(44, repository.LastUserId);
        Xunit.Assert.Equal(new OrderSearchCriteria(null, null), repository.LastSearchCriteria);
        var order = Xunit.Assert.Single(result);
        Xunit.Assert.Equal(21, order.OrderId);
        Xunit.Assert.Equal(44, order.UserId);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CustomerCanViewOwnOrderDetailWithRequiredUserId()
    {
        var repository = new FakeOrderRepository();
        repository.SeedOrder(CreateOrder(orderId: 30, userId: 44, OrderStatus.Confirmed));
        var service = CreateService(repository, UserRole.Customer, userId: 44);

        var detail = await service.GetOrderDetailAsync(30, Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(1, repository.GetDetailCallCount);
        Xunit.Assert.Equal(30, repository.LastOrderId);
        Xunit.Assert.Equal(44, repository.LastRequiredUserId);
        Xunit.Assert.Equal(30, detail.OrderId);
        Xunit.Assert.Equal(44, detail.UserId);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CustomerViewingAnotherUsersOrderReceivesOrderNotFound()
    {
        var repository = new FakeOrderRepository();
        repository.SeedOrder(CreateOrder(orderId: 31, userId: 99, OrderStatus.Pending));
        var service = CreateService(repository, UserRole.Customer, userId: 44);

        var exception = await Xunit.Assert.ThrowsAsync<OrderNotFoundException>(() =>
            service.GetOrderDetailAsync(31, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(31, exception.OrderId);
        Xunit.Assert.Equal(44, repository.LastRequiredUserId);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task AdminCanViewAnyOrderDetailAndReceivesNotFoundWhenMissing()
    {
        var repository = new FakeOrderRepository();
        repository.SeedOrder(CreateOrder(orderId: 32, userId: 99, OrderStatus.Pending));
        var service = CreateService(repository, UserRole.Admin, userId: 1);

        var detail = await service.GetOrderDetailAsync(32, Xunit.TestContext.Current.CancellationToken);
        Xunit.Assert.Null(repository.LastRequiredUserId);
        Xunit.Assert.Equal(32, detail.OrderId);

        await Xunit.Assert.ThrowsAsync<OrderNotFoundException>(() =>
            service.GetOrderDetailAsync(999, Xunit.TestContext.Current.CancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task AdminCanAdvanceStatusSequentiallyFromPendingToConfirmedToCompleted()
    {
        var repository = new FakeOrderRepository();
        repository.SeedOrder(CreateOrder(orderId: 50, userId: 15, OrderStatus.Pending));
        var service = CreateService(repository, UserRole.Admin, userId: 1);

        await service.AdvanceStatusAsync(50, OrderStatus.Confirmed, Xunit.TestContext.Current.CancellationToken);
        Xunit.Assert.Equal(OrderStatus.Pending, repository.LastExpectedStatus);
        Xunit.Assert.Equal(OrderStatus.Confirmed, repository.LastNewStatus);

        await service.AdvanceStatusAsync(50, OrderStatus.Completed, Xunit.TestContext.Current.CancellationToken);
        Xunit.Assert.Equal(OrderStatus.Confirmed, repository.LastExpectedStatus);
        Xunit.Assert.Equal(OrderStatus.Completed, repository.LastNewStatus);
        Xunit.Assert.Equal(2, repository.UpdateStatusCallCount);
    }

    [Xunit.Theory]
    [Xunit.Trait("Category", "Unit")]
    [Xunit.InlineData(OrderStatus.Pending, OrderStatus.Completed)]
    [Xunit.InlineData(OrderStatus.Confirmed, OrderStatus.Pending)]
    [Xunit.InlineData(OrderStatus.Completed, OrderStatus.Confirmed)]
    [Xunit.InlineData(OrderStatus.Completed, OrderStatus.Pending)]
    [Xunit.InlineData(OrderStatus.Pending, OrderStatus.Pending)]
    [Xunit.InlineData(OrderStatus.Confirmed, OrderStatus.Confirmed)]
    [Xunit.InlineData(OrderStatus.Completed, OrderStatus.Completed)]
    public async Task InvalidStatusTransitionsAreRejectedBeforeUpdate(OrderStatus currentStatus, OrderStatus targetStatus)
    {
        var repository = new FakeOrderRepository();
        repository.SeedOrder(CreateOrder(orderId: 60, userId: 15, currentStatus));
        var service = CreateService(repository, UserRole.Admin, userId: 1);

        var exception = await Xunit.Assert.ThrowsAsync<OrderInvalidStatusTransitionException>(() =>
            service.AdvanceStatusAsync(60, targetStatus, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(60, exception.OrderId);
        Xunit.Assert.Equal(currentStatus, exception.CurrentStatus);
        Xunit.Assert.Equal(targetStatus, exception.TargetStatus);
        Xunit.Assert.Equal(0, repository.UpdateStatusCallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task InvalidTargetStatusEnumIsRejectedBeforeRepositoryCalls()
    {
        var repository = new FakeOrderRepository();
        var service = CreateService(repository, UserRole.Admin, userId: 1);

        await Xunit.Assert.ThrowsAsync<OrderValidationException>(() =>
            service.AdvanceStatusAsync(60, (OrderStatus)999, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, repository.GetDetailCallCount);
        Xunit.Assert.Equal(0, repository.UpdateStatusCallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task RepositoryUpdateResultsMapToExpectedExceptions()
    {
        var repository = new FakeOrderRepository
        {
            NextUpdateResult = OrderStatusUpdateResult.NotFound
        };
        repository.SeedOrder(CreateOrder(orderId: 70, userId: 15, OrderStatus.Pending));
        var service = CreateService(repository, UserRole.Admin, userId: 1);

        var notFound = await Xunit.Assert.ThrowsAsync<OrderNotFoundException>(() =>
            service.AdvanceStatusAsync(70, OrderStatus.Confirmed, Xunit.TestContext.Current.CancellationToken));
        Xunit.Assert.Equal(70, notFound.OrderId);

        repository.NextUpdateResult = OrderStatusUpdateResult.StatusConflict;
        var conflict = await Xunit.Assert.ThrowsAsync<OrderStatusConflictException>(() =>
            service.AdvanceStatusAsync(70, OrderStatus.Confirmed, Xunit.TestContext.Current.CancellationToken));
        Xunit.Assert.Equal(70, conflict.OrderId);
        Xunit.Assert.Equal(OrderStatus.Pending, conflict.ExpectedStatus);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task AdvanceStatusThrowsOrderNotFoundWhenOrderDoesNotExist()
    {
        var repository = new FakeOrderRepository();
        var service = CreateService(repository, UserRole.Admin, userId: 1);

        await Xunit.Assert.ThrowsAsync<OrderNotFoundException>(() =>
            service.AdvanceStatusAsync(404, OrderStatus.Confirmed, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(1, repository.GetDetailCallCount);
        Xunit.Assert.Equal(0, repository.UpdateStatusCallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task InvalidInputValidationFailsBeforeRepositoryCalls()
    {
        var repository = new FakeOrderRepository();
        var adminService = CreateService(repository, UserRole.Admin, userId: 1);
        var customerService = CreateService(repository, UserRole.Customer, userId: 12);
        var longTerm = new string('a', 151);

        await Xunit.Assert.ThrowsAsync<OrderValidationException>(() =>
            adminService.GetOrderDetailAsync(0, Xunit.TestContext.Current.CancellationToken));
        await Xunit.Assert.ThrowsAsync<OrderValidationException>(() =>
            customerService.GetOrderDetailAsync(-5, Xunit.TestContext.Current.CancellationToken));
        await Xunit.Assert.ThrowsAsync<OrderValidationException>(() =>
            adminService.AdvanceStatusAsync(0, OrderStatus.Confirmed, Xunit.TestContext.Current.CancellationToken));
        await Xunit.Assert.ThrowsAsync<OrderValidationException>(() =>
            adminService.GetAllOrdersAsync(new OrderSearchCriteria(longTerm), Xunit.TestContext.Current.CancellationToken));
        await Xunit.Assert.ThrowsAsync<OrderValidationException>(() =>
            customerService.GetMyOrdersAsync(new OrderSearchCriteria(Status: (OrderStatus)99),
                Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, repository.SearchCallCount);
        Xunit.Assert.Equal(0, repository.GetByUserIdCallCount);
        Xunit.Assert.Equal(0, repository.GetDetailCallCount);
        Xunit.Assert.Equal(0, repository.UpdateStatusCallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CancellationTokenIsForwardedAndOperationCanceledIsPropagated()
    {
        using var cts = new CancellationTokenSource();
        var repository = new FakeOrderRepository();
        repository.SeedOrder(CreateOrder(orderId: 80, userId: 15, OrderStatus.Pending));
        var adminService = CreateService(repository, UserRole.Admin, userId: 1);
        var customerService = CreateService(repository, UserRole.Customer, userId: 15);

        await adminService.GetAllOrdersAsync(cancellationToken: cts.Token);
        Xunit.Assert.Equal(cts.Token, repository.LastCancellationToken);

        await customerService.GetMyOrdersAsync(cancellationToken: cts.Token);
        Xunit.Assert.Equal(cts.Token, repository.LastCancellationToken);

        await adminService.AdvanceStatusAsync(80, OrderStatus.Confirmed, cts.Token);
        Xunit.Assert.Equal(cts.Token, repository.LastCancellationToken);

        using var canceledCts = new CancellationTokenSource();
        canceledCts.Cancel();
        await Xunit.Assert.ThrowsAsync<OperationCanceledException>(() =>
            adminService.GetAllOrdersAsync(cancellationToken: canceledCts.Token));
    }

    private static OrderService CreateService(FakeOrderRepository repository, UserRole role, int userId)
    {
        var session = new UserSession();
        session.SetUser(new SessionUser(userId, role.ToString().ToLowerInvariant(), $"{role} User", role));
        return new OrderService(repository, session);
    }

    private static OrderDetailDto CreateOrder(int orderId, int userId, OrderStatus status) => new(
        OrderId: orderId,
        UserId: userId,
        CustomerUsername: $"customer{userId}",
        CustomerFullName: $"Customer {userId}",
        OrderDate: new DateTime(2026, 12, 13, 10, 0, 0),
        TotalAmount: 25.00m,
        Status: status,
        PaymentStatus: "Paid",
        Items:
        [
            new OrderItemDetailDto(orderId * 10, 4, "Apple", 12.50m, 2, 25.00m)
        ]);

    private sealed class FakeOrderRepository : IOrderRepository
    {
        private readonly Dictionary<int, OrderDetailDto> _orders = [];

        public int SearchCallCount { get; private set; }
        public int GetByUserIdCallCount { get; private set; }
        public int GetDetailCallCount { get; private set; }
        public int UpdateStatusCallCount { get; private set; }
        public int LastUserId { get; private set; }
        public int LastOrderId { get; private set; }
        public int? LastRequiredUserId { get; private set; }
        public OrderSearchCriteria? LastSearchCriteria { get; private set; }
        public OrderStatus LastExpectedStatus { get; private set; }
        public OrderStatus LastNewStatus { get; private set; }
        public CancellationToken LastCancellationToken { get; private set; }
        public OrderStatusUpdateResult? NextUpdateResult { get; set; }

        public void SeedOrder(OrderDetailDto order) => _orders[order.OrderId] = order;

        public Task<IReadOnlyList<OrderSummaryDto>> SearchAsync(OrderSearchCriteria criteria,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SearchCallCount++;
            LastSearchCriteria = criteria;
            LastCancellationToken = cancellationToken;
            return Task.FromResult<IReadOnlyList<OrderSummaryDto>>(
                _orders.Values.Select(ToSummary).ToArray());
        }

        public Task<IReadOnlyList<OrderSummaryDto>> GetByUserIdAsync(int userId, OrderSearchCriteria? criteria = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GetByUserIdCallCount++;
            LastUserId = userId;
            LastSearchCriteria = criteria;
            LastCancellationToken = cancellationToken;
            return Task.FromResult<IReadOnlyList<OrderSummaryDto>>(
                _orders.Values.Where(order => order.UserId == userId).Select(ToSummary).ToArray());
        }

        public Task<OrderDetailDto?> GetDetailByIdAsync(int orderId, int? requiredUserId = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GetDetailCallCount++;
            LastOrderId = orderId;
            LastRequiredUserId = requiredUserId;
            LastCancellationToken = cancellationToken;

            if (!_orders.TryGetValue(orderId, out var detail))
                return Task.FromResult<OrderDetailDto?>(null);

            if (requiredUserId is not null && detail.UserId != requiredUserId.Value)
                return Task.FromResult<OrderDetailDto?>(null);

            return Task.FromResult<OrderDetailDto?>(detail);
        }

        public Task<OrderStatusUpdateResult> UpdateStatusAsync(int orderId, OrderStatus expectedCurrentStatus,
            OrderStatus newStatus, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            UpdateStatusCallCount++;
            LastOrderId = orderId;
            LastExpectedStatus = expectedCurrentStatus;
            LastNewStatus = newStatus;
            LastCancellationToken = cancellationToken;

            if (NextUpdateResult is not null)
                return Task.FromResult(NextUpdateResult.Value);

            if (!_orders.TryGetValue(orderId, out var existing))
                return Task.FromResult(OrderStatusUpdateResult.NotFound);

            if (existing.Status != expectedCurrentStatus)
                return Task.FromResult(OrderStatusUpdateResult.StatusConflict);

            _orders[orderId] = existing with { Status = newStatus };
            return Task.FromResult(OrderStatusUpdateResult.Updated);
        }

        private static OrderSummaryDto ToSummary(OrderDetailDto detail) => new(
            detail.OrderId,
            detail.UserId,
            detail.CustomerUsername,
            detail.CustomerFullName,
            detail.OrderDate,
            detail.Items.Sum(item => item.Quantity),
            detail.Items.Select(item => item.ProductId).Distinct().Count(),
            detail.TotalAmount,
            detail.Status,
            detail.PaymentStatus);
    }
}
