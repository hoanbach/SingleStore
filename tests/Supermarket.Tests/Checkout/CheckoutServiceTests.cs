using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;
using Supermarket.Core.Services;

namespace Supermarket.Tests.Checkout;

public sealed class CheckoutServiceTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CustomerCheckoutUsesSessionUserIdAndReturnsServerCalculatedTotal()
    {
        var snapshot = CreateSnapshot(
            new CheckoutSnapshotItem(4, "Apple", 12.50m, 2, 8, true),
            new CheckoutSnapshotItem(9, "Bread", 3.25m, 3, 5, true));
        var repository = new FakeCheckoutRepository(snapshot);
        repository.Receipt = CreateReceipt(51, snapshot.Items);
        var payment = new FakePaymentSimulator(true);
        var service = CreateService(repository, payment, UserRole.Customer, 73);

        var result = await CheckoutAsync(service, ToRequest(snapshot));

        Xunit.Assert.Equal(73, repository.LastUserId);
        Xunit.Assert.Equal(1, repository.CheckoutCallCount);
        Xunit.Assert.Equal(34.75m, payment.LastAmount);
        Xunit.Assert.Equal(34.75m, result.TotalAmount);
        Xunit.Assert.Equal(51, result.OrderId);
        Xunit.Assert.Equal(OrderStatus.Pending, result.Status);
        Xunit.Assert.Equal("Paid", result.PaymentStatus);
        Xunit.Assert.Equal(2, result.Items.Count);
        Xunit.Assert.Equal(25m, result.Items[0].LineTotal);
        Xunit.Assert.Equal(9.75m, result.Items[1].LineTotal);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task MissingSessionAndAdminAreRejectedBeforeRepositoryOrPaymentCalls()
    {
        var repository = new FakeCheckoutRepository(CreateSnapshot(
            new CheckoutSnapshotItem(4, "Apple", 12m, 1, 5, true)));
        var payment = new FakePaymentSimulator(true);
        var noSession = new CheckoutService(repository, new UserSession(), payment);
        var admin = CreateService(repository, payment, UserRole.Admin, 10);
        var request = ToRequest(repository.Snapshot);

        await Xunit.Assert.ThrowsAsync<CheckoutAuthorizationException>(() => CheckoutAsync(noSession, request));
        await Xunit.Assert.ThrowsAsync<CheckoutAuthorizationException>(() => CheckoutAsync(admin, request));

        Xunit.Assert.Equal(0, repository.SnapshotCallCount);
        Xunit.Assert.Equal(0, repository.CheckoutCallCount);
        Xunit.Assert.Equal(0, payment.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CheckoutRequestDoesNotContainUserOrCartIdentity()
    {
        var repository = new FakeCheckoutRepository(CreateSnapshot(
            new CheckoutSnapshotItem(4, "Apple", 12m, 1, 5, true)));
        var service = CreateService(repository, new FakePaymentSimulator(true), UserRole.Customer, 31);

        await CheckoutAsync(service, ToRequest(repository.Snapshot));

        Xunit.Assert.Equal(31, repository.LastUserId);
        Xunit.Assert.Equal(new[] { "Items" },
            typeof(CheckoutRequest).GetProperties().Select(property => property.Name).ToArray());
        Xunit.Assert.DoesNotContain(typeof(CheckoutRequest).GetProperties(),
            property => property.Name is "UserId" or "CartId" or "TotalAmount");
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task EmptyCartIsRejectedBeforePaymentOrWrite()
    {
        var repository = new FakeCheckoutRepository(CreateSnapshot());
        var payment = new FakePaymentSimulator(true);
        var service = CreateService(repository, payment, UserRole.Customer, 21);

        await Xunit.Assert.ThrowsAsync<CheckoutCartEmptyException>(() =>
            CheckoutAsync(service, new CheckoutRequest(Array.Empty<CheckoutLineConfirmationDto>())));

        Xunit.Assert.Equal(0, repository.CheckoutCallCount);
        Xunit.Assert.Equal(0, payment.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task ChangedProductNameRequiresConfirmationAgain()
    {
        await AssertSnapshotChangeRejectedAsync(
            confirmed: new CheckoutSnapshotItem(4, "Old name", 12m, 1, 5, true),
            current: new CheckoutSnapshotItem(4, "New name", 12m, 5, 5, true));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task ChangedPriceRequiresConfirmationAgain()
    {
        await AssertSnapshotChangeRejectedAsync(
            confirmed: new CheckoutSnapshotItem(4, "Apple", 12m, 1, 5, true),
            current: new CheckoutSnapshotItem(4, "Apple", 13m, 5, 5, true));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task ChangedQuantityRequiresConfirmationAgain()
    {
        await AssertSnapshotChangeRejectedAsync(
            confirmed: new CheckoutSnapshotItem(4, "Apple", 12m, 1, 5, true),
            current: new CheckoutSnapshotItem(4, "Apple", 12m, 2, 5, true));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task PaymentFailureDoesNotCallRepositoryWrite()
    {
        var snapshot = CreateSnapshot(new CheckoutSnapshotItem(4, "Apple", 12m, 2, 5, true));
        var repository = new FakeCheckoutRepository(snapshot);
        var payment = new FakePaymentSimulator(false);
        var service = CreateService(repository, payment, UserRole.Customer, 29);

        await Xunit.Assert.ThrowsAsync<CheckoutPaymentFailedException>(() =>
            CheckoutAsync(service, ToRequest(snapshot)));

        Xunit.Assert.Equal(1, repository.SnapshotCallCount);
        Xunit.Assert.Equal(0, repository.CheckoutCallCount);
        Xunit.Assert.Equal(24m, payment.LastAmount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task InactiveProductIsRejectedBeforePaymentOrWrite()
    {
        var snapshot = CreateSnapshot(new CheckoutSnapshotItem(4, "Apple", 12m, 1, 5, false));
        var repository = new FakeCheckoutRepository(snapshot);
        var payment = new FakePaymentSimulator(true);
        var service = CreateService(repository, payment, UserRole.Customer, 29);

        await Xunit.Assert.ThrowsAsync<CheckoutProductUnavailableException>(() =>
            CheckoutAsync(service, ToRequest(snapshot)));

        Xunit.Assert.Equal(0, repository.CheckoutCallCount);
        Xunit.Assert.Equal(0, payment.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task InsufficientStockIsRejectedBeforePaymentOrWrite()
    {
        var snapshot = CreateSnapshot(new CheckoutSnapshotItem(4, "Apple", 12m, 3, 2, true));
        var repository = new FakeCheckoutRepository(snapshot);
        var payment = new FakePaymentSimulator(true);
        var service = CreateService(repository, payment, UserRole.Customer, 29);

        var exception = await Xunit.Assert.ThrowsAsync<CheckoutInsufficientStockException>(() =>
            CheckoutAsync(service, ToRequest(snapshot)));

        Xunit.Assert.Equal(3, exception.RequestedQuantity);
        Xunit.Assert.Equal(2, exception.StockQuantity);
        Xunit.Assert.Equal(0, repository.CheckoutCallCount);
        Xunit.Assert.Equal(0, payment.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task DuplicateProductInConfirmedSnapshotIsRejected()
    {
        var repository = new FakeCheckoutRepository(CreateSnapshot(
            new CheckoutSnapshotItem(4, "Apple", 12m, 2, 5, true)));
        var payment = new FakePaymentSimulator(true);
        var service = CreateService(repository, payment, UserRole.Customer, 29);
        var duplicate = new CheckoutLineConfirmationDto(4, "Apple", 12m, 2);

        await Xunit.Assert.ThrowsAsync<CheckoutValidationException>(() =>
            CheckoutAsync(service, new CheckoutRequest(new[] { duplicate, duplicate })));

        Xunit.Assert.Equal(0, repository.SnapshotCallCount);
        Xunit.Assert.Equal(0, payment.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task TotalOutsideDecimal18Scale2IsRejected()
    {
        var snapshot = CreateSnapshot(
            new CheckoutSnapshotItem(4, "A", 9000000000000000m, 1, 1, true),
            new CheckoutSnapshotItem(5, "B", 9000000000000000m, 1, 1, true));
        var repository = new FakeCheckoutRepository(snapshot);
        var payment = new FakePaymentSimulator(true);
        var service = CreateService(repository, payment, UserRole.Customer, 29);

        await Xunit.Assert.ThrowsAsync<CheckoutTotalOverflowException>(() =>
            CheckoutAsync(service, ToRequest(snapshot)));

        Xunit.Assert.Equal(0, repository.CheckoutCallCount);
        Xunit.Assert.Equal(0, payment.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task AmbiguousCommitExceptionIsNotRetriedByService()
    {
        var snapshot = CreateSnapshot(new CheckoutSnapshotItem(4, "Apple", 12m, 1, 5, true));
        var repository = new FakeCheckoutRepository(snapshot)
        {
            CheckoutException = new CheckoutOutcomeUnknownException(new TimeoutException())
        };
        var service = CreateService(repository, new FakePaymentSimulator(true), UserRole.Customer, 29);

        await Xunit.Assert.ThrowsAsync<CheckoutOutcomeUnknownException>(() =>
            CheckoutAsync(service, ToRequest(snapshot)));

        Xunit.Assert.Equal(1, repository.CheckoutCallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task NullRequestIsRejectedBeforeDependenciesAreCalled()
    {
        var repository = new FakeCheckoutRepository(CreateSnapshot(
            new CheckoutSnapshotItem(4, "Apple", 12m, 1, 5, true)));
        var payment = new FakePaymentSimulator(true);
        var service = CreateService(repository, payment, UserRole.Customer, 29);

        await Xunit.Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.CheckoutAsync(null!, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, repository.SnapshotCallCount);
        Xunit.Assert.Equal(0, repository.CheckoutCallCount);
        Xunit.Assert.Equal(0, payment.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task InvalidConfirmationFieldsAreRejectedBeforePaymentOrRepositoryAccess()
    {
        CheckoutRequest[] invalidRequests =
        [
            new(new[] { new CheckoutLineConfirmationDto(0, "Apple", 12m, 1) }),
            new(new[] { new CheckoutLineConfirmationDto(-1, "Apple", 12m, 1) }),
            new(new[] { new CheckoutLineConfirmationDto(4, null!, 12m, 1) }),
            new(new[] { new CheckoutLineConfirmationDto(4, "  ", 12m, 1) }),
            new(new[] { new CheckoutLineConfirmationDto(4, new string('x', 151), 12m, 1) }),
            new(new[] { new CheckoutLineConfirmationDto(4, "Apple", -0.01m, 1) }),
            new(new[] { new CheckoutLineConfirmationDto(4, "Apple", 10000000000000000m, 1) }),
            new(new[] { new CheckoutLineConfirmationDto(4, "Apple", 12.345m, 1) }),
            new(new[] { new CheckoutLineConfirmationDto(4, "Apple", 12m, 0) }),
            new(new[] { new CheckoutLineConfirmationDto(4, "Apple", 12m, -1) }),
            new CheckoutRequest(new CheckoutLineConfirmationDto[] { null! }),
            new CheckoutRequest(null!)
        ];

        foreach (var request in invalidRequests)
        {
            var repository = new FakeCheckoutRepository(CreateSnapshot(
                new CheckoutSnapshotItem(4, "Apple", 12m, 1, 5, true)));
            var payment = new FakePaymentSimulator(true);
            var service = CreateService(repository, payment, UserRole.Customer, 29);

            await Xunit.Assert.ThrowsAsync<CheckoutValidationException>(() => CheckoutAsync(service, request));

            Xunit.Assert.Equal(0, repository.SnapshotCallCount);
            Xunit.Assert.Equal(0, repository.CheckoutCallCount);
            Xunit.Assert.Equal(0, payment.CallCount);
        }

    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task ChangedProductSetRequiresConfirmationAgain()
    {
        var current = CreateSnapshot(new CheckoutSnapshotItem(5, "Bread", 3m, 1, 5, true));
        var repository = new FakeCheckoutRepository(current);
        var payment = new FakePaymentSimulator(true);
        var service = CreateService(repository, payment, UserRole.Customer, 29);
        var request = new CheckoutRequest(new[]
        {
            new CheckoutLineConfirmationDto(4, "Apple", 12m, 1)
        });

        await Xunit.Assert.ThrowsAsync<CheckoutSnapshotChangedException>(() => CheckoutAsync(service, request));

        Xunit.Assert.Equal(1, repository.SnapshotCallCount);
        Xunit.Assert.Equal(0, repository.CheckoutCallCount);
        Xunit.Assert.Equal(0, payment.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task LineTotalOutsideDecimal18Scale2IsRejectedBeforePaymentOrWrite()
    {
        var snapshot = CreateSnapshot(
            new CheckoutSnapshotItem(4, "Bulk item", 6000000000000000m, 2, 2, true));
        var repository = new FakeCheckoutRepository(snapshot);
        var payment = new FakePaymentSimulator(true);
        var service = CreateService(repository, payment, UserRole.Customer, 29);

        await Xunit.Assert.ThrowsAsync<CheckoutTotalOverflowException>(() =>
            CheckoutAsync(service, ToRequest(snapshot)));

        Xunit.Assert.Equal(0, repository.CheckoutCallCount);
        Xunit.Assert.Equal(0, payment.CallCount);
    }

    private static Task<CheckoutResultDto> CheckoutAsync(CheckoutService service, CheckoutRequest request) =>
        service.CheckoutAsync(request, Xunit.TestContext.Current.CancellationToken);

    private static async Task AssertSnapshotChangeRejectedAsync(
        CheckoutSnapshotItem confirmed, CheckoutSnapshotItem current)
    {
        var repository = new FakeCheckoutRepository(CreateSnapshot(current));
        var payment = new FakePaymentSimulator(true);
        var service = CreateService(repository, payment, UserRole.Customer, 29);

        await Xunit.Assert.ThrowsAsync<CheckoutSnapshotChangedException>(() =>
            CheckoutAsync(service, ToRequest(CreateSnapshot(confirmed))));

        Xunit.Assert.Equal(0, repository.CheckoutCallCount);
        Xunit.Assert.Equal(0, payment.CallCount);
    }

    private static CheckoutService CreateService(FakeCheckoutRepository repository,
        FakePaymentSimulator payment, UserRole role, int userId)
    {
        var session = new UserSession();
        session.SetUser(new SessionUser(userId, "customer", "Customer", role));
        return new CheckoutService(repository, session, payment);
    }

    private static CheckoutSnapshot CreateSnapshot(params CheckoutSnapshotItem[] items) => new(items);

    private static CheckoutRequest ToRequest(CheckoutSnapshot snapshot) => new(
        snapshot.Items.Select(item =>
            new CheckoutLineConfirmationDto(item.ProductId, item.ProductName, item.UnitPrice, item.Quantity)).ToArray());

    private static CheckoutReceipt CreateReceipt(int orderId, IReadOnlyList<CheckoutSnapshotItem> items)
    {
        var total = items.Sum(item => item.UnitPrice * item.Quantity);
        var order = new Order
        {
            OrderId = orderId,
            UserId = 73,
            OrderDate = new DateTime(2026, 12, 12),
            TotalAmount = total,
            Status = OrderStatus.Pending,
            PaymentStatus = "Paid"
        };
        var orderItems = items.Select((item, index) => new OrderItem
        {
            OrderItemId = index + 1,
            OrderId = orderId,
            ProductId = item.ProductId,
            ProductNameSnapshot = item.ProductName,
            UnitPrice = item.UnitPrice,
            Quantity = item.Quantity
        }).ToArray();
        return new CheckoutReceipt(order, orderItems);
    }

    private sealed class FakeCheckoutRepository(CheckoutSnapshot snapshot) : ICheckoutRepository
    {
        public CheckoutSnapshot Snapshot { get; } = snapshot;
        public int SnapshotCallCount { get; private set; }
        public int CheckoutCallCount { get; private set; }
        public int LastUserId { get; private set; }
        public Exception? CheckoutException { get; init; }
        public CheckoutReceipt? Receipt { get; set; }

        public Task<CheckoutSnapshot> GetSnapshotAsync(int userId, CancellationToken cancellationToken = default)
        {
            SnapshotCallCount++;
            LastUserId = userId;
            return Task.FromResult(Snapshot);
        }

        public Task<CheckoutReceipt> CheckoutAsync(int userId, CheckoutRequest request,
            CancellationToken cancellationToken = default)
        {
            CheckoutCallCount++;
            LastUserId = userId;
            if (CheckoutException is not null) return Task.FromException<CheckoutReceipt>(CheckoutException);
            return Task.FromResult(Receipt ?? CreateReceipt(51, Snapshot.Items));
        }
    }

    private sealed class FakePaymentSimulator(bool succeeds) : IPaymentSimulator
    {
        public int CallCount { get; private set; }
        public decimal LastAmount { get; private set; }

        public Task<bool> SimulateAsync(decimal amount, CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastAmount = amount;
            return Task.FromResult(succeeds);
        }
    }
}
