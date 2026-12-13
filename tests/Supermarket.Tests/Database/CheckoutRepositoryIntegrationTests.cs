using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.DTOs;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;
using Supermarket.Core.Enums;
using Supermarket.Core.Services;
using Supermarket.Infrastructure.Data;
using Supermarket.Infrastructure.Repositories;

namespace Supermarket.Tests.Database;

[Xunit.Collection(DatabaseIntegrationCollection.Name)]
public sealed class CheckoutRepositoryIntegrationTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task CheckoutPersistsSnapshotsAndUpdatesOnlyPurchasedData()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 9, quantity: 2);
        await scope.AddSecondProductAsync(price: 3.25m, stock: 7, quantity: 3);
        var confirmed = await scope.GetRequestAsync();

        var result = await RunCheckoutAsync(scope.Service(), confirmed);

        Xunit.Assert.Equal(2, result.Items.Count);
        Xunit.Assert.Equal(34.75m, result.TotalAmount);
        Xunit.Assert.All(result.Items, line => Xunit.Assert.True(line.LineTotal > 0));
        var orderItems = await scope.ReadOrderItemsAsync();
        Xunit.Assert.Equal(confirmed.Items.Count, orderItems.Count);
        foreach (var expected in confirmed.Items)
        {
            var actual = Xunit.Assert.Single(orderItems, item => item.ProductId == expected.ProductId);
            Xunit.Assert.Equal(expected.ProductId, actual.ProductId);
            Xunit.Assert.Equal(expected.ProductName, actual.ProductNameSnapshot);
            Xunit.Assert.Equal(expected.UnitPrice, actual.UnitPrice);
            Xunit.Assert.Equal(expected.Quantity, actual.Quantity);
        }

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(1, state.OrderCount);
        Xunit.Assert.Equal(2, state.OrderItemCount);
        Xunit.Assert.Equal(0, state.CartItemCount);
        Xunit.Assert.Equal(1, state.CartCount);
        Xunit.Assert.Equal(7, state.FirstProductStock);
        Xunit.Assert.Equal(4, state.SecondProductStock);
        Xunit.Assert.Equal(scope.ProductName, state.FirstOrderItemName);
        Xunit.Assert.Equal(12.50m, state.FirstOrderItemPrice);
        Xunit.Assert.Equal(34.75m, state.OrderTotal);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task InactiveProductIsRejectedWithoutChangingCartStockOrOrders()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var confirmed = await scope.GetRequestAsync();
        await scope.SetProductActiveAsync(false);

        await Xunit.Assert.ThrowsAsync<CheckoutProductUnavailableException>(() => RunCheckoutAsync(scope.Service(), confirmed));

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(0, state.OrderCount);
        Xunit.Assert.Equal(5, state.FirstProductStock);
        Xunit.Assert.Equal(1, state.CartItemCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task InsufficientCurrentStockIsRejectedWithoutPartialWrites()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var confirmed = await scope.GetRequestAsync();
        await scope.SetProductStockAsync(1);

        await Xunit.Assert.ThrowsAsync<CheckoutInsufficientStockException>(() => RunCheckoutAsync(scope.Service(), confirmed));

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(0, state.OrderCount);
        Xunit.Assert.Equal(1, state.FirstProductStock);
        Xunit.Assert.Equal(1, state.CartItemCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task ChangedPriceRequiresNewCustomerConfirmation()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var confirmed = await scope.GetRequestAsync();
        await scope.SetProductPriceAsync(13m);

        await Xunit.Assert.ThrowsAsync<CheckoutSnapshotChangedException>(() => RunCheckoutAsync(scope.Service(), confirmed));

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(0, state.OrderCount);
        Xunit.Assert.Equal(5, state.FirstProductStock);
        Xunit.Assert.Equal(1, state.CartItemCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task SnapshotChangeAfterServicePreflightIsRejectedWithoutWrites()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var confirmed = await scope.GetRequestAsync();
        var payment = new CallbackPaymentSimulator(() => scope.SetProductPriceAsync(13m));
        var service = scope.Service(payment);

        await Xunit.Assert.ThrowsAsync<CheckoutSnapshotChangedException>(() =>
            RunCheckoutAsync(service, confirmed));

        Xunit.Assert.Equal(1, payment.CallCount);
        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(0, state.OrderCount);
        Xunit.Assert.Equal(0, state.OrderItemCount);
        Xunit.Assert.Equal(5, state.FirstProductStock);
        Xunit.Assert.Equal(1, state.CartItemCount);
        Xunit.Assert.Equal(1, state.CartCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task PaymentFailureDoesNotCreateOrderOrDecrementStock()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var confirmed = await scope.GetRequestAsync();

        await Xunit.Assert.ThrowsAsync<CheckoutPaymentFailedException>(() =>
            RunCheckoutAsync(scope.Service(paymentSucceeds: false), confirmed));

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(0, state.OrderCount);
        Xunit.Assert.Equal(0, state.OrderItemCount);
        Xunit.Assert.Equal(5, state.FirstProductStock);
        Xunit.Assert.Equal(1, state.CartItemCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task InjectedFailureRollsBackOrderLinesStockAndCartChanges()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var confirmed = await scope.GetRequestAsync();
        var repository = scope.Repository(_ => throw new InjectedCheckoutFailureException());
        var service = scope.Service(repository);

        await Xunit.Assert.ThrowsAsync<InjectedCheckoutFailureException>(() => RunCheckoutAsync(service, confirmed));

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(0, state.OrderCount);
        Xunit.Assert.Equal(0, state.OrderItemCount);
        Xunit.Assert.Equal(5, state.FirstProductStock);
        Xunit.Assert.Equal(1, state.CartItemCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task Deadlock1205BeforeCommitRetriesCompleteTransactionAndSucceedsOnce()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var confirmed = await scope.GetRequestAsync();
        await using var deadlock = await scope.CreateDeadlockCoordinatorAsync(deadlocksToTrigger: 1);
        var repository = scope.Repository(_ => deadlock.OnFaultPoint());
        var service = scope.Service(repository);

        var result = await RunCheckoutAsync(service, confirmed);
        await deadlock.AwaitCompetitorsAsync();

        Xunit.Assert.Equal(2, deadlock.FaultPointCalls);
        Xunit.Assert.True(result.OrderId > 0);
        Xunit.Assert.Equal(25.00m, result.TotalAmount);
        Xunit.Assert.Equal(OrderStatus.Pending, result.Status);
        Xunit.Assert.Equal("Paid", result.PaymentStatus);
        var line = Xunit.Assert.Single(result.Items);
        Xunit.Assert.Equal(scope.ProductId, line.ProductId);
        Xunit.Assert.Equal(2, line.Quantity);

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(1, state.OrderCount);
        Xunit.Assert.Equal(1, state.OrderItemCount);
        Xunit.Assert.Equal(25.00m, state.OrderTotal);
        Xunit.Assert.Equal(3, state.FirstProductStock);
        Xunit.Assert.Equal(0, state.CartItemCount);

        var storedItem = Xunit.Assert.Single(await scope.ReadOrderItemsAsync());
        Xunit.Assert.Equal(scope.ProductId, storedItem.ProductId);
        Xunit.Assert.Equal(scope.ProductName, storedItem.ProductNameSnapshot);
        Xunit.Assert.Equal(12.50m, storedItem.UnitPrice);
        Xunit.Assert.Equal(2, storedItem.Quantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task Deadlock1205ExceedingRetryLimitRollsBackAndPreservesOriginalSqlException()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var confirmed = await scope.GetRequestAsync();
        await using var deadlock = await scope.CreateDeadlockCoordinatorAsync(deadlocksToTrigger: 3);
        var repository = scope.Repository(_ => deadlock.OnFaultPoint());
        var service = scope.Service(repository);

        var exception = await Xunit.Assert.ThrowsAsync<CheckoutPersistenceException>(() => RunCheckoutAsync(service, confirmed));
        await deadlock.AwaitCompetitorsAsync();

        Xunit.Assert.Equal(3, deadlock.FaultPointCalls);
        var sqlException = Xunit.Assert.IsType<SqlException>(exception.InnerException);
        Xunit.Assert.Equal(1205, sqlException.Number);

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(0, state.OrderCount);
        Xunit.Assert.Equal(0, state.OrderItemCount);
        Xunit.Assert.Equal(5, state.FirstProductStock);
        Xunit.Assert.Equal(1, state.CartItemCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task AmbiguousCommitFailureMapsToOutcomeUnknownWithoutRetryOrRollback()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var confirmed = await scope.GetRequestAsync();
        var originalException = new TimeoutException("Simulated post-commit timeout.");
        var faultPointCalls = 0;
        var commitCalls = 0;
        var repository = scope.Repository(
            _ => Interlocked.Increment(ref faultPointCalls),
            async (transaction, ct) =>
            {
                Interlocked.Increment(ref commitCalls);
                await transaction.CommitAsync(ct);
                throw originalException;
            });
        var service = scope.Service(repository);

        var thrown = await Xunit.Assert.ThrowsAsync<CheckoutOutcomeUnknownException>(
            () => RunCheckoutAsync(service, confirmed));

        Xunit.Assert.Same(originalException, thrown.InnerException);
        Xunit.Assert.Equal(1, commitCalls);
        Xunit.Assert.Equal(1, faultPointCalls);

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(1, state.OrderCount);
        Xunit.Assert.Equal(1, state.OrderItemCount);
        Xunit.Assert.Equal(25.00m, state.OrderTotal);
        Xunit.Assert.Equal(3, state.FirstProductStock);
        Xunit.Assert.Equal(0, state.CartItemCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task Commit1205RetriesCompleteTransactionAndSucceedsOnce()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var confirmed = await scope.GetRequestAsync();
        await using var deadlock = await scope.CreateCategoryDeadlockCoordinatorAsync(deadlocksToTrigger: 1);
        var faultPointCalls = 0;
        var commitCalls = 0;
        var repository = scope.Repository(
            _ => Interlocked.Increment(ref faultPointCalls),
            async (transaction, ct) =>
            {
                if (Interlocked.Increment(ref commitCalls) == 1)
                {
                    await deadlock.TriggerDeadlockAtCommitAsync(transaction, scope.CategoryId, ct);
                    return;
                }

                await transaction.CommitAsync(ct);
            });
        var service = scope.Service(repository);

        var result = await RunCheckoutAsync(service, confirmed);
        await deadlock.AwaitCompetitorsAsync();

        Xunit.Assert.Equal(2, commitCalls);
        Xunit.Assert.Equal(2, faultPointCalls);
        Xunit.Assert.True(result.OrderId > 0);
        Xunit.Assert.Equal(25.00m, result.TotalAmount);
        Xunit.Assert.Equal(OrderStatus.Pending, result.Status);
        Xunit.Assert.Equal("Paid", result.PaymentStatus);
        var line = Xunit.Assert.Single(result.Items);
        Xunit.Assert.Equal(scope.ProductId, line.ProductId);
        Xunit.Assert.Equal(2, line.Quantity);

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(1, state.OrderCount);
        Xunit.Assert.Equal(1, state.OrderItemCount);
        Xunit.Assert.Equal(25.00m, state.OrderTotal);
        Xunit.Assert.Equal(3, state.FirstProductStock);
        Xunit.Assert.Equal(0, state.CartItemCount);

        var storedItem = Xunit.Assert.Single(await scope.ReadOrderItemsAsync());
        Xunit.Assert.Equal(scope.ProductId, storedItem.ProductId);
        Xunit.Assert.Equal(scope.ProductName, storedItem.ProductNameSnapshot);
        Xunit.Assert.Equal(12.50m, storedItem.UnitPrice);
        Xunit.Assert.Equal(2, storedItem.Quantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task ConcurrentCheckoutRequestsForOneCartCreateOnlyOneOrder()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 5, quantity: 2);
        var request = await scope.GetRequestAsync();
        var barrier = new AsyncConcurrencyBarrier(participantCount: 2, TimeSpan.FromSeconds(10));
        var payment1 = new CallbackPaymentSimulator(ct => barrier.SignalAndWaitAsync(ct));
        var payment2 = new CallbackPaymentSimulator(ct => barrier.SignalAndWaitAsync(ct));
        var service1 = scope.Service(payment1);
        var service2 = scope.Service(payment2);

        var results = await Task.WhenAll(
            TryCheckoutAsync(scope.UserId, service1, request),
            TryCheckoutAsync(scope.UserId, service2, request));

        Xunit.Assert.Equal(2, barrier.ArrivedCount);
        Xunit.Assert.Equal(1, payment1.CallCount);
        Xunit.Assert.Equal(1, payment2.CallCount);

        var winner = Xunit.Assert.Single(results, result => result.Succeeded);
        var loser = Xunit.Assert.Single(results, result => !result.Succeeded);
        Xunit.Assert.NotNull(winner.Result);
        Xunit.Assert.True(winner.Result.OrderId > 0);
        Xunit.Assert.Equal(25.00m, winner.Result.TotalAmount);
        Xunit.Assert.Equal(OrderStatus.Pending, winner.Result.Status);
        Xunit.Assert.Equal("Paid", winner.Result.PaymentStatus);
        var resultLine = Xunit.Assert.Single(winner.Result.Items);
        Xunit.Assert.Equal(scope.ProductId, resultLine.ProductId);
        Xunit.Assert.Equal(2, resultLine.Quantity);
        Xunit.Assert.Equal(25.00m, resultLine.LineTotal);
        Xunit.Assert.IsType<CheckoutCartEmptyException>(loser.Error);

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(1, state.OrderCount);
        Xunit.Assert.Equal(1, state.OrderItemCount);
        Xunit.Assert.Equal(25.00m, state.OrderTotal);
        Xunit.Assert.Equal(scope.UserId, state.OrderUserId);
        Xunit.Assert.Equal(3, state.FirstProductStock);
        Xunit.Assert.Equal(0, state.CartItemCount);
        Xunit.Assert.Equal(1, state.CartCount);

        var orderItem = Xunit.Assert.Single(await scope.ReadOrderItemsAsync());
        Xunit.Assert.Equal(scope.ProductId, orderItem.ProductId);
        Xunit.Assert.Equal(scope.ProductName, orderItem.ProductNameSnapshot);
        Xunit.Assert.Equal(12.50m, orderItem.UnitPrice);
        Xunit.Assert.Equal(2, orderItem.Quantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task TwoCustomersCompetingForLastUnitCannotOversell()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 1, quantity: 1);
        var secondUserId = await scope.AddSecondCustomerWithSameProductAsync();
        var firstRequest = await scope.GetRequestAsync();
        var secondRequest = await scope.GetRequestAsync(secondUserId);
        var barrier = new AsyncConcurrencyBarrier(participantCount: 2, TimeSpan.FromSeconds(10));
        var firstPayment = new CallbackPaymentSimulator(ct => barrier.SignalAndWaitAsync(ct));
        var secondPayment = new CallbackPaymentSimulator(ct => barrier.SignalAndWaitAsync(ct));

        var outcomes = await Task.WhenAll(
            TryCheckoutAsync(scope.UserId, scope.Service(firstPayment), firstRequest),
            TryCheckoutAsync(secondUserId, scope.Service(secondPayment, secondUserId), secondRequest));

        Xunit.Assert.Equal(2, barrier.ArrivedCount);
        Xunit.Assert.Equal(1, firstPayment.CallCount);
        Xunit.Assert.Equal(1, secondPayment.CallCount);

        var winner = Xunit.Assert.Single(outcomes, result => result.Succeeded);
        var loser = Xunit.Assert.Single(outcomes, result => !result.Succeeded);
        Xunit.Assert.NotEqual(winner.UserId, loser.UserId);
        Xunit.Assert.NotNull(winner.Result);
        Xunit.Assert.True(winner.Result.OrderId > 0);
        Xunit.Assert.Equal(12.50m, winner.Result.TotalAmount);
        Xunit.Assert.Equal(OrderStatus.Pending, winner.Result.Status);
        Xunit.Assert.Equal("Paid", winner.Result.PaymentStatus);
        var winnerLine = Xunit.Assert.Single(winner.Result.Items);
        Xunit.Assert.Equal(scope.ProductId, winnerLine.ProductId);
        Xunit.Assert.Equal(1, winnerLine.Quantity);

        var insufficient = Xunit.Assert.IsType<CheckoutInsufficientStockException>(loser.Error);
        Xunit.Assert.Equal(scope.ProductId, insufficient.ProductId);
        Xunit.Assert.Equal(1, insufficient.RequestedQuantity);
        Xunit.Assert.Equal(0, insufficient.StockQuantity);

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(1, state.OrderCount);
        Xunit.Assert.Equal(1, state.OrderItemCount);
        Xunit.Assert.Equal(12.50m, state.OrderTotal);
        Xunit.Assert.Equal(winner.UserId, state.OrderUserId);
        Xunit.Assert.True(state.FirstProductStock >= 0);
        Xunit.Assert.Equal(0, state.FirstProductStock);
        Xunit.Assert.Equal(1, state.CartItemCount);
        Xunit.Assert.Equal(0, winner.UserId == scope.UserId ? state.FirstUserCartItemCount : state.SecondUserCartItemCount);
        Xunit.Assert.Equal(1, loser.UserId == scope.UserId ? state.FirstUserCartItemCount : state.SecondUserCartItemCount);

        var winnerOrderItem = Xunit.Assert.Single(await scope.ReadOrderItemsAsync(winner.UserId));
        Xunit.Assert.Equal(scope.ProductId, winnerOrderItem.ProductId);
        Xunit.Assert.Equal(scope.ProductName, winnerOrderItem.ProductNameSnapshot);
        Xunit.Assert.Equal(12.50m, winnerOrderItem.UnitPrice);
        Xunit.Assert.Equal(1, winnerOrderItem.Quantity);
        Xunit.Assert.Empty(await scope.ReadOrderItemsAsync(loser.UserId));

        var loserCartRequest = await scope.GetRequestAsync(loser.UserId);
        var loserCartLine = Xunit.Assert.Single(loserCartRequest.Items);
        Xunit.Assert.Equal(scope.ProductId, loserCartLine.ProductId);
        Xunit.Assert.Equal(1, loserCartLine.Quantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task RepeatingSuccessfulRequestDoesNotCreateDuplicateOrder()
    {
        await using var scope = await CheckoutFixture.CreateAsync(stock: 4, quantity: 1);
        var request = await scope.GetRequestAsync();
        await RunCheckoutAsync(scope.Service(), request);

        await Xunit.Assert.ThrowsAsync<CheckoutCartEmptyException>(() => RunCheckoutAsync(scope.Service(), request));

        var state = await scope.ReadStateAsync();
        Xunit.Assert.Equal(1, state.OrderCount);
        Xunit.Assert.Equal(3, state.FirstProductStock);
    }

    private static Task<CheckoutResultDto> RunCheckoutAsync(CheckoutService service, CheckoutRequest request) =>
        service.CheckoutAsync(request, Xunit.TestContext.Current.CancellationToken);

    private static async Task<CheckoutAttempt> TryCheckoutAsync(int userId, CheckoutService service, CheckoutRequest request)
    {
        try
        {
            var result = await service.CheckoutAsync(request, Xunit.TestContext.Current.CancellationToken);
            return new CheckoutAttempt(userId, result, null);
        }
        catch (Exception exception)
        {
            return new CheckoutAttempt(userId, null, exception);
        }
    }

    private sealed record CheckoutAttempt(int UserId, CheckoutResultDto? Result, Exception? Error)
    {
        public bool Succeeded => Result is not null;
    }
    private sealed class InjectedCheckoutFailureException : Exception { }

    private sealed class AsyncConcurrencyBarrier(int participantCount, TimeSpan timeout)
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivedCount;

        public int ArrivedCount => Volatile.Read(ref _arrivedCount);

        public async Task SignalAndWaitAsync(CancellationToken cancellationToken = default)
        {
            var arrived = Interlocked.Increment(ref _arrivedCount);
            if (arrived > participantCount)
                throw new InvalidOperationException("Too many participants entered concurrency barrier.");

            if (arrived == participantCount)
            {
                _released.TrySetResult();
                return;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            try
            {
                await _released.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"Concurrency barrier timed out after {timeout.TotalSeconds:0.##}s with {ArrivedCount}/{participantCount} participants.",
                    exception);
            }
        }
    }

    private sealed class CallbackPaymentSimulator(Func<CancellationToken, Task> callback) : IPaymentSimulator
    {
        private int _callCount;

        public CallbackPaymentSimulator(Func<Task> callback)
            : this(_ => callback()) { }

        public int CallCount => Volatile.Read(ref _callCount);

        public async Task<bool> SimulateAsync(decimal amount, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _callCount);
            await callback(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    private sealed class FixedPaymentSimulator(bool succeeds) : IPaymentSimulator
    {
        public Task<bool> SimulateAsync(decimal amount, CancellationToken cancellationToken = default) => Task.FromResult(succeeds);
    }

    private sealed class CheckoutFixture : IAsyncDisposable
    {
        private readonly SqlConnectionFactory _factory;
        private readonly string _fixtureKey = Guid.NewGuid().ToString("N");
        private readonly List<int> _userIds = [];
        private int? _categoryId;
        private int? _productId;
        private int? _secondProductId;
        private int? _cartId;
        private string? _productName;

        private CheckoutFixture(SqlConnectionFactory factory) => _factory = factory;
        public int UserId => _userIds[0];
        public int CategoryId => _categoryId ?? throw new InvalidOperationException("Category fixture is not initialized.");
        public int ProductId => _productId ?? throw new InvalidOperationException("Product fixture is not initialized.");
        public string ProductName => _productName ?? throw new InvalidOperationException("Product fixture is not initialized.");

        public static async Task<CheckoutFixture> CreateAsync(int stock, int quantity)
        {
            var factory = TestDatabaseGuard.FromConfigurationOrSkip();
            await using (var verify = await factory.OpenConnectionAsync(Xunit.TestContext.Current.CancellationToken))
                Xunit.Assert.Equal(TestDatabaseGuard.ExpectedDatabase, verify.Database, ignoreCase: true);

            var fixture = new CheckoutFixture(factory);
            try
            {
                await fixture.CreateRecordsAsync(stock, quantity);
                return fixture;
            }
            catch
            {
                await fixture.DisposeAsync();
                throw;
            }
        }

        public CheckoutRepository Repository(
            Action<CheckoutFaultPoint>? faultInjection = null,
            Func<SqlTransaction, CancellationToken, Task>? commitTransaction = null) =>
            new(() => _factory, faultInjection, commitTransaction);

        public CheckoutService Service(int? userId = null, bool paymentSucceeds = true) =>
            Service(Repository(), userId, paymentSucceeds);

        public CheckoutService Service(IPaymentSimulator paymentSimulator, int? userId = null) =>
            Service(Repository(), paymentSimulator, userId);

        public CheckoutService Service(CheckoutRepository repository, int? userId = null) =>
            Service(repository, userId, paymentSucceeds: true);

        private CheckoutService Service(CheckoutRepository repository, int? userId, bool paymentSucceeds) =>
            Service(repository, new FixedPaymentSimulator(paymentSucceeds), userId);

        private CheckoutService Service(CheckoutRepository repository, IPaymentSimulator paymentSimulator, int? userId)
        {
            var session = new UserSession();
            session.SetUser(new SessionUser(userId ?? UserId, "checkout_fixture", "Checkout Fixture", UserRole.Customer));
            return new CheckoutService(repository, session, paymentSimulator);
        }

        public async Task<CheckoutRequest> GetRequestAsync(int? userId = null)
        {
            var snapshot = await Repository().GetSnapshotAsync(userId ?? UserId, Xunit.TestContext.Current.CancellationToken);
            return new CheckoutRequest(snapshot.Items.Select(item =>
                new CheckoutLineConfirmationDto(item.ProductId, item.ProductName, item.UnitPrice, item.Quantity)).ToArray());
        }

        public async Task AddSecondProductAsync(decimal price, int stock, int quantity)
        {
            await using var connection = await OpenTestConnectionAsync();
            _secondProductId = await InsertProductAsync(connection, _categoryId!.Value,
                "Bread fixture " + Guid.NewGuid().ToString("N"), price, stock);
            await InsertCartItemAsync(connection, _cartId!.Value, _secondProductId.Value, quantity);
        }

        public async Task<int> AddSecondCustomerWithSameProductAsync()
        {
            await using var connection = await OpenTestConnectionAsync();
            var userId = await InsertUserAsync(connection, "Customer");
            _userIds.Add(userId);
            var cartId = await InsertCartAsync(connection, userId);
            await InsertCartItemAsync(connection, cartId, _productId!.Value, 1);
            return userId;
        }

        public async Task SetProductActiveAsync(bool isActive) =>
            await ExecuteProductUpdateAsync("UPDATE dbo.Products SET IsActive = @Value WHERE ProductId = @ProductId;",
                command => command.Parameters.Add("@Value", SqlDbType.Bit).Value = isActive);

        public async Task SetProductStockAsync(int stock) =>
            await ExecuteProductUpdateAsync("UPDATE dbo.Products SET StockQuantity = @Value WHERE ProductId = @ProductId;",
                command => command.Parameters.Add("@Value", SqlDbType.Int).Value = stock);

        public async Task SetProductPriceAsync(decimal price) =>
            await ExecuteProductUpdateAsync("UPDATE dbo.Products SET Price = @Value WHERE ProductId = @ProductId;",
                command => { var parameter = command.Parameters.Add("@Value", SqlDbType.Decimal); parameter.Precision = 18; parameter.Scale = 2; parameter.Value = price; });

        public async Task<DatabaseState> ReadStateAsync()
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand("""
                SELECT
                    (SELECT COUNT(*) FROM dbo.Orders WHERE UserId IN (@UserId, @SecondUserId)) AS OrderCount,
                    (SELECT COUNT(*) FROM dbo.OrderItems oi JOIN dbo.Orders o ON o.OrderId = oi.OrderId WHERE o.UserId IN (@UserId, @SecondUserId)) AS OrderItemCount,
                    (SELECT COUNT(*) FROM dbo.CartItems ci JOIN dbo.Carts c ON c.CartId = ci.CartId WHERE c.UserId = @UserId OR c.UserId = @SecondUserId) AS CartItemCount,
                    (SELECT COUNT(*) FROM dbo.Carts WHERE UserId = @UserId) AS CartCount,
                    (SELECT StockQuantity FROM dbo.Products WHERE ProductId = @ProductId) AS FirstProductStock,
                    (SELECT StockQuantity FROM dbo.Products WHERE ProductId = @SecondProductId) AS SecondProductStock,
                    (SELECT TOP (1) oi.ProductNameSnapshot FROM dbo.OrderItems oi JOIN dbo.Orders o ON o.OrderId = oi.OrderId WHERE o.UserId = @UserId ORDER BY o.OrderId DESC, oi.OrderItemId) AS FirstOrderItemName,
                    (SELECT TOP (1) oi.UnitPrice FROM dbo.OrderItems oi JOIN dbo.Orders o ON o.OrderId = oi.OrderId WHERE o.UserId = @UserId ORDER BY o.OrderId DESC, oi.OrderItemId) AS FirstOrderItemPrice,
                    (SELECT TOP (1) o.TotalAmount FROM dbo.Orders o WHERE o.UserId IN (@UserId, @SecondUserId) ORDER BY o.OrderId DESC) AS OrderTotal,
                    (SELECT TOP (1) o.UserId FROM dbo.Orders o WHERE o.UserId IN (@UserId, @SecondUserId) ORDER BY o.OrderId DESC) AS OrderUserId,
                    (SELECT COUNT(*) FROM dbo.CartItems ci JOIN dbo.Carts c ON c.CartId = ci.CartId WHERE c.UserId = @UserId) AS FirstUserCartItemCount,
                    (SELECT COUNT(*) FROM dbo.CartItems ci JOIN dbo.Carts c ON c.CartId = ci.CartId WHERE c.UserId = @SecondUserId) AS SecondUserCartItemCount;
                """, connection);
            command.Parameters.Add("@UserId", SqlDbType.Int).Value = UserId;
            command.Parameters.Add("@SecondUserId", SqlDbType.Int).Value = _userIds.Count > 1 ? _userIds[1] : -1;
            command.Parameters.Add("@ProductId", SqlDbType.Int).Value = _productId!.Value;
            command.Parameters.Add("@SecondProductId", SqlDbType.Int).Value = _secondProductId ?? -1;
            await using var reader = await command.ExecuteReaderAsync();
            Xunit.Assert.True(await reader.ReadAsync());
            return new DatabaseState(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3),
                reader.GetInt32(4), _secondProductId is null ? 0 : reader.GetInt32(5),
                reader.IsDBNull(6) ? null : reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetDecimal(7),
                reader.IsDBNull(8) ? null : reader.GetDecimal(8),
                reader.IsDBNull(9) ? null : reader.GetInt32(9), reader.GetInt32(10), reader.GetInt32(11));
        }

        public async Task<IReadOnlyList<StoredOrderItem>> ReadOrderItemsAsync(int? userId = null)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand("""
                SELECT oi.ProductId, oi.ProductNameSnapshot, oi.UnitPrice, oi.Quantity
                FROM dbo.OrderItems oi
                INNER JOIN dbo.Orders o ON o.OrderId = oi.OrderId
                WHERE o.UserId = @UserId
                ORDER BY oi.OrderItemId;
                """, connection);
            command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId ?? UserId;

            var items = new List<StoredOrderItem>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                items.Add(new StoredOrderItem(reader.GetInt32(0), reader.GetString(1), reader.GetDecimal(2),
                    reader.GetInt32(3)));
            }

            return items;
        }

        private async Task CreateRecordsAsync(int stock, int quantity)
        {
            await using var connection = await OpenTestConnectionAsync();
            _userIds.Add(await InsertUserAsync(connection, "Customer"));
            _categoryId = await InsertCategoryAsync(connection);
            _productName = "Apple fixture " + Guid.NewGuid().ToString("N");
            _productId = await InsertProductAsync(connection, _categoryId.Value, _productName, 12.50m, stock);
            _cartId = await InsertCartAsync(connection, UserId);
            await InsertCartItemAsync(connection, _cartId.Value, _productId.Value, quantity);
        }

        private async Task<SqlConnection> OpenTestConnectionAsync()
        {
            var connection = await _factory.OpenConnectionAsync(Xunit.TestContext.Current.CancellationToken);
            if (!string.Equals(connection.Database, TestDatabaseGuard.ExpectedDatabase, StringComparison.OrdinalIgnoreCase))
            {
                await connection.DisposeAsync();
                throw new InvalidOperationException("Checkout integration fixture refused unexpected database.");
            }
            return connection;
        }

        private async Task ExecuteProductUpdateAsync(string sql, Action<SqlCommand> addValue)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand(sql, connection);
            addValue(command);
            command.Parameters.Add("@ProductId", SqlDbType.Int).Value = _productId!.Value;
            Xunit.Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        public async Task<DeadlockCoordinator> CreateDeadlockCoordinatorAsync(int deadlocksToTrigger)
        {
            var competitors = new List<DeadlockCompetitor>(deadlocksToTrigger);
            try
            {
                for (var i = 0; i < deadlocksToTrigger; i++)
                {
                    competitors.Add(await DeadlockCompetitor.CreateHoldingCartLockAsync(
                        OpenTestConnectionAsync, _cartId!.Value, _productId!.Value));
                }

                return new DeadlockCoordinator(OpenTestConnectionAsync, competitors);
            }
            catch
            {
                foreach (var competitor in competitors)
                    await competitor.DisposeAsync();
                throw;
            }
        }

        public async Task<DeadlockCoordinator> CreateCategoryDeadlockCoordinatorAsync(int deadlocksToTrigger)
        {
            var competitors = new List<DeadlockCompetitor>(deadlocksToTrigger);
            try
            {
                for (var i = 0; i < deadlocksToTrigger; i++)
                {
                    competitors.Add(await DeadlockCompetitor.CreateHoldingCategoryLockAsync(
                        OpenTestConnectionAsync, _categoryId!.Value, _productId!.Value));
                }

                return new DeadlockCoordinator(OpenTestConnectionAsync, competitors);
            }
            catch
            {
                foreach (var competitor in competitors)
                    await competitor.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_userIds.Count == 0) return;
            await using var connection = await _factory.OpenConnectionAsync(CancellationToken.None);
            if (!string.Equals(connection.Database, TestDatabaseGuard.ExpectedDatabase, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Checkout integration cleanup refused unexpected database.");

            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, CancellationToken.None);
            try
            {
                foreach (var userId in _userIds)
                {
                    await ExecuteDeleteAsync(connection, (SqlTransaction)transaction,
                        "DELETE oi FROM dbo.OrderItems oi JOIN dbo.Orders o ON o.OrderId = oi.OrderId WHERE o.UserId = @Id;", userId);
                    await ExecuteDeleteAsync(connection, (SqlTransaction)transaction,
                        "DELETE dbo.Orders WHERE UserId = @Id;", userId);
                    await ExecuteDeleteAsync(connection, (SqlTransaction)transaction,
                        "DELETE ci FROM dbo.CartItems ci JOIN dbo.Carts c ON c.CartId = ci.CartId WHERE c.UserId = @Id;", userId);
                    await ExecuteDeleteAsync(connection, (SqlTransaction)transaction,
                        "DELETE dbo.Carts WHERE UserId = @Id;", userId);
                }
                if (_productId is not null) await ExecuteDeleteAsync(connection, (SqlTransaction)transaction, "DELETE dbo.Products WHERE ProductId = @Id;", _productId.Value);
                if (_secondProductId is not null) await ExecuteDeleteAsync(connection, (SqlTransaction)transaction, "DELETE dbo.Products WHERE ProductId = @Id;", _secondProductId.Value);
                if (_categoryId is not null) await ExecuteDeleteAsync(connection, (SqlTransaction)transaction, "DELETE dbo.Categories WHERE CategoryId = @Id;", _categoryId.Value);
                foreach (var userId in _userIds) await ExecuteDeleteAsync(connection, (SqlTransaction)transaction, "DELETE dbo.Users WHERE UserId = @Id;", userId);
                await transaction.CommitAsync(CancellationToken.None);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }

        private static async Task ExecuteDeleteAsync(SqlConnection connection, SqlTransaction transaction, string sql, int id)
        {
            await using var command = new SqlCommand(sql, connection, transaction);
            command.Parameters.Add("@Id", SqlDbType.Int).Value = id;
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        private static async Task<int> InsertUserAsync(SqlConnection connection, string role)
        {
            await using var command = new SqlCommand("""
                INSERT dbo.Users (Username, PasswordHash, FullName, Role)
                OUTPUT INSERTED.UserId
                VALUES (@Username, N'test-only-hash', N'Checkout Test', @Role);
                """, connection);
            command.Parameters.Add("@Username", SqlDbType.NVarChar, 50).Value = "m08_" + Guid.NewGuid().ToString("N");
            command.Parameters.Add("@Role", SqlDbType.NVarChar, 20).Value = role;
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        private async Task<int> InsertCategoryAsync(SqlConnection connection)
        {
            await using var command = new SqlCommand("INSERT dbo.Categories (Name) OUTPUT INSERTED.CategoryId VALUES (@Name);", connection);
            command.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = "m08_" + _fixtureKey;
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        private static async Task<int> InsertProductAsync(SqlConnection connection, int categoryId, string name, decimal price, int stock)
        {
            await using var command = new SqlCommand("""
                INSERT dbo.Products (CategoryId, Name, Price, StockQuantity, IsActive)
                OUTPUT INSERTED.ProductId VALUES (@CategoryId, @Name, @Price, @Stock, 1);
                """, connection);
            command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = categoryId;
            command.Parameters.Add("@Name", SqlDbType.NVarChar, 150).Value = name;
            var priceParameter = command.Parameters.Add("@Price", SqlDbType.Decimal); priceParameter.Precision = 18; priceParameter.Scale = 2; priceParameter.Value = price;
            command.Parameters.Add("@Stock", SqlDbType.Int).Value = stock;
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        private static async Task<int> InsertCartAsync(SqlConnection connection, int userId)
        {
            await using var command = new SqlCommand("INSERT dbo.Carts (UserId) OUTPUT INSERTED.CartId VALUES (@UserId);", connection);
            command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        private static async Task InsertCartItemAsync(SqlConnection connection, int cartId, int productId, int quantity)
        {
            await using var command = new SqlCommand("INSERT dbo.CartItems (CartId, ProductId, Quantity) VALUES (@CartId, @ProductId, @Quantity);", connection);
            command.Parameters.Add("@CartId", SqlDbType.Int).Value = cartId;
            command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
            command.Parameters.Add("@Quantity", SqlDbType.Int).Value = quantity;
            await command.ExecuteNonQueryAsync();
        }

        internal sealed record DatabaseState(int OrderCount, int OrderItemCount, int CartItemCount, int CartCount,
            int FirstProductStock, int SecondProductStock, string? FirstOrderItemName, decimal? FirstOrderItemPrice,
            decimal? OrderTotal, int? OrderUserId, int FirstUserCartItemCount, int SecondUserCartItemCount);
        internal sealed record StoredOrderItem(int ProductId, string ProductNameSnapshot, decimal UnitPrice, int Quantity);

        internal sealed class DeadlockCoordinator : IAsyncDisposable
        {
            private readonly Func<Task<SqlConnection>> _openConnection;
            private readonly IReadOnlyList<DeadlockCompetitor> _competitors;
            private readonly List<Task> _competitorTasks = [];
            private int _faultPointCalls;

            public DeadlockCoordinator(Func<Task<SqlConnection>> openConnection, IReadOnlyList<DeadlockCompetitor> competitors)
            {
                _openConnection = openConnection;
                _competitors = competitors;
            }

            public int FaultPointCalls => Volatile.Read(ref _faultPointCalls);

            public void OnFaultPoint()
            {
                var callIndex = Interlocked.Increment(ref _faultPointCalls) - 1;
                if (callIndex >= _competitors.Count) return;

                var competitor = _competitors[callIndex];
                var task = competitor.AcquireProductLockAndReleaseAsync();
                _competitorTasks.Add(task);
                WaitUntilSessionBlockedAsync(competitor.Spid, TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            }

            public async Task TriggerDeadlockAtCommitAsync(
                SqlTransaction transaction, int categoryId, CancellationToken cancellationToken)
            {
                var callIndex = Interlocked.Increment(ref _faultPointCalls) - 1;
                if (callIndex >= _competitors.Count) return;

                var competitor = _competitors[callIndex];
                var task = competitor.AcquireProductLockAndReleaseAsync();
                _competitorTasks.Add(task);
                await WaitUntilSessionBlockedAsync(competitor.Spid, TimeSpan.FromSeconds(10));

                await using var command = new SqlCommand(
                    "UPDATE dbo.Categories SET Name = Name WHERE CategoryId = @CategoryId;",
                    transaction.Connection, transaction);
                command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = categoryId;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            public async Task AwaitCompetitorsAsync()
            {
                if (_competitorTasks.Count > 0)
                    await Task.WhenAll(_competitorTasks);
            }

            private async Task WaitUntilSessionBlockedAsync(int spid, TimeSpan timeout)
            {
                var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
                await using var monitorConnection = await _openConnection();
                while (Environment.TickCount64 < deadline)
                {
                    await using var command = new SqlCommand("""
                        SELECT blocking_session_id
                        FROM sys.dm_exec_requests
                        WHERE session_id = @Spid AND blocking_session_id > 0;
                        """, monitorConnection);
                    command.Parameters.Add("@Spid", SqlDbType.Int).Value = spid;
                    var result = await command.ExecuteScalarAsync(Xunit.TestContext.Current.CancellationToken);
                    if (result is not null and not DBNull)
                        return;

                    await Task.Delay(15, Xunit.TestContext.Current.CancellationToken);
                }

                throw new TimeoutException($"Deadlock competitor SPID {spid} did not enter lock wait within {timeout.TotalSeconds:0.##}s.");
            }

            public async ValueTask DisposeAsync()
            {
                foreach (var competitor in _competitors)
                    await competitor.DisposeAsync();
            }
        }

        internal sealed class DeadlockCompetitor : IAsyncDisposable
        {
            private readonly SqlConnection _connection;
            private readonly SqlTransaction _transaction;
            private readonly int _productId;

            private DeadlockCompetitor(SqlConnection connection, SqlTransaction transaction, int spid, int productId)
            {
                _connection = connection;
                _transaction = transaction;
                Spid = spid;
                _productId = productId;
            }

            public int Spid { get; }

            public static Task<DeadlockCompetitor> CreateHoldingCartLockAsync(
                Func<Task<SqlConnection>> openConnection, int cartId, int productId) =>
                CreateHoldingLockAsync(
                    openConnection,
                    "SELECT CartItemId FROM dbo.CartItems WITH (HOLDLOCK) WHERE CartId = @TargetId;",
                    cartId,
                    productId);

            public static Task<DeadlockCompetitor> CreateHoldingCategoryLockAsync(
                Func<Task<SqlConnection>> openConnection, int categoryId, int productId) =>
                CreateHoldingLockAsync(
                    openConnection,
                    "SELECT CategoryId FROM dbo.Categories WITH (HOLDLOCK) WHERE CategoryId = @TargetId;",
                    categoryId,
                    productId);

            private static async Task<DeadlockCompetitor> CreateHoldingLockAsync(
                Func<Task<SqlConnection>> openConnection, string lockSql, int targetId, int productId)
            {
                var connection = await openConnection();
                try
                {
                    await using (var priorityCommand = new SqlCommand("SET DEADLOCK_PRIORITY HIGH;", connection))
                        await priorityCommand.ExecuteNonQueryAsync(Xunit.TestContext.Current.CancellationToken);

                    int spid;
                    await using (var spidCommand = new SqlCommand("SELECT @@SPID;", connection))
                        spid = Convert.ToInt32(await spidCommand.ExecuteScalarAsync(Xunit.TestContext.Current.CancellationToken));

                    var transaction = (SqlTransaction)await connection.BeginTransactionAsync(
                        IsolationLevel.RepeatableRead, Xunit.TestContext.Current.CancellationToken);
                    try
                    {
                        await using var lockCommand = new SqlCommand(lockSql, connection, transaction);
                        lockCommand.Parameters.Add("@TargetId", SqlDbType.Int).Value = targetId;
                        await using var reader = await lockCommand.ExecuteReaderAsync(Xunit.TestContext.Current.CancellationToken);
                        while (await reader.ReadAsync(Xunit.TestContext.Current.CancellationToken)) { }

                        return new DeadlockCompetitor(connection, transaction, spid, productId);
                    }
                    catch
                    {
                        await transaction.DisposeAsync();
                        throw;
                    }
                }
                catch
                {
                    await connection.DisposeAsync();
                    throw;
                }
            }

            public async Task AcquireProductLockAndReleaseAsync()
            {
                try
                {
                    await using var command = new SqlCommand(
                        "UPDATE dbo.Products SET StockQuantity = StockQuantity WHERE ProductId = @ProductId;",
                        _connection, _transaction);
                    command.Parameters.Add("@ProductId", SqlDbType.Int).Value = _productId;
                    await command.ExecuteNonQueryAsync(Xunit.TestContext.Current.CancellationToken);
                }
                finally
                {
                    await _transaction.RollbackAsync(CancellationToken.None);
                }
            }

            public async ValueTask DisposeAsync()
            {
                await _transaction.DisposeAsync();
                await _connection.DisposeAsync();
            }
        }
    }
}
