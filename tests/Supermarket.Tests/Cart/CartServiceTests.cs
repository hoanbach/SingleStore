using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;
using Supermarket.Core.Services;
using CoreCart = Supermarket.Core.Models.Cart;

namespace Supermarket.Tests.ShoppingCart;

public sealed class CartServiceTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CustomerCanGetCartAndRepositoryReceivesSessionUserId()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer, userId: 42);

        var cart = await service.GetCartAsync(token);

        Xunit.Assert.Equal(42, repository.LastUserId);
        Xunit.Assert.Equal(462, cart.CartId);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task MissingSessionAndAdminAreRejectedBeforeRepositoryCalls()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var noSession = new CartService(repository, new UserSession());
        var admin = CreateService(repository, UserRole.Admin);

        await Xunit.Assert.ThrowsAsync<CartAuthorizationException>(() => noSession.GetCartAsync(token));
        await Xunit.Assert.ThrowsAsync<CartAuthorizationException>(() => admin.ClearCartAsync(token));

        Xunit.Assert.Equal(0, repository.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task RequestDoesNotContainUserOrCartIdentity()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer, userId: 23);

        await service.AddItemAsync(new AddCartItemRequest(7, 1), token);

        Xunit.Assert.Equal(23, repository.LastUserId);
        Xunit.Assert.Equal(new[] { "ProductId", "Quantity" },
            typeof(AddCartItemRequest).GetProperties().Select(property => property.Name).ToArray());
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task AddRejectsMissingOrInactiveProductAndInvalidQuantity()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer);

        await Xunit.Assert.ThrowsAsync<CartProductNotFoundException>(() =>
            service.AddItemAsync(new AddCartItemRequest(99, 1), token));
        repository.Products[7].IsActive = false;
        await Xunit.Assert.ThrowsAsync<ProductUnavailableException>(() =>
            service.AddItemAsync(new AddCartItemRequest(7, 1), token));
        await Xunit.Assert.ThrowsAsync<CartValidationException>(() =>
            service.AddItemAsync(new AddCartItemRequest(7, 0), token));
        await Xunit.Assert.ThrowsAsync<CartValidationException>(() =>
            service.AddItemAsync(new AddCartItemRequest(7, -1), token));
        await Xunit.Assert.ThrowsAsync<CartValidationException>(() =>
            service.AddItemAsync(new AddCartItemRequest(0, 1), token));

        Xunit.Assert.Equal(0, repository.WriteCalls);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task AddMergesDuplicateProductAndRejectsCombinedQuantityOverStockWithoutWriting()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer);
        await service.AddItemAsync(new AddCartItemRequest(7, 2), token);
        var itemId = repository.Items.Single().CartItemId;

        var result = await service.AddItemAsync(new AddCartItemRequest(7, 2), token);

        Xunit.Assert.Single(result.Items);
        Xunit.Assert.Equal(4, result.Items[0].Quantity);
        var writesBeforeReject = repository.WriteCalls;
        await Xunit.Assert.ThrowsAsync<CartQuantityExceedsStockException>(() =>
            service.AddItemAsync(new AddCartItemRequest(7, 2), token));
        Xunit.Assert.Equal(writesBeforeReject, repository.WriteCalls);
        Xunit.Assert.Equal(itemId, repository.Items.Single().CartItemId);
        Xunit.Assert.Equal(4, repository.Items.Single().Quantity);
        Xunit.Assert.Equal(5, repository.Products[7].StockQuantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task UpdateRejectsNegativeAndExcessQuantityAndAllowsRemovingInactiveProduct()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer);
        var added = await service.AddItemAsync(new AddCartItemRequest(7, 2), token);
        var itemId = added.Items[0].CartItemId;

        await Xunit.Assert.ThrowsAsync<CartValidationException>(() => service.UpdateQuantityAsync(itemId, -1, token));
        await Xunit.Assert.ThrowsAsync<CartQuantityExceedsStockException>(() => service.UpdateQuantityAsync(itemId, 6, token));
        repository.Products[7].IsActive = false;
        await Xunit.Assert.ThrowsAsync<ProductUnavailableException>(() => service.UpdateQuantityAsync(itemId, 3, token));

        var afterRemove = await service.UpdateQuantityAsync(itemId, 0, token);
        Xunit.Assert.Empty(afterRemove.Items);
        Xunit.Assert.Equal(5, repository.Products[7].StockQuantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task UpdateRejectsQuantityAboveReducedActiveStockWithoutChangingCart()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer);
        var added = await service.AddItemAsync(new AddCartItemRequest(7, 3), token);
        var itemId = added.Items.Single().CartItemId;
        repository.Products[7].StockQuantity = 2;
        var writesBeforeUpdate = repository.WriteCalls;

        var exception = await Xunit.Assert.ThrowsAsync<CartQuantityExceedsStockException>(
            () => service.UpdateQuantityAsync(itemId, 3, token));

        Xunit.Assert.Equal(3L, exception.RequestedQuantity);
        Xunit.Assert.Equal(2, exception.StockQuantity);
        Xunit.Assert.Equal(writesBeforeUpdate, repository.WriteCalls);
        Xunit.Assert.Equal(3, repository.Items.Single().Quantity);
        Xunit.Assert.True(repository.Products[7].IsActive);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task UpdateAcceptsValidPositiveQuantityAndReturnsUpdatedCart()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer);
        var added = await service.AddItemAsync(new AddCartItemRequest(7, 2), token);

        var updated = await service.UpdateQuantityAsync(added.Items.Single().CartItemId, 4, token);

        Xunit.Assert.Equal(4, updated.Items.Single().Quantity);
        Xunit.Assert.Equal(400m, updated.Items.Single().LineTotal);
        Xunit.Assert.Equal(1, repository.UpdateCalls);
        Xunit.Assert.Equal(5, repository.Products[7].StockQuantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task DuplicateAddBeyondIntMaximumPreservesRequestedLongInException()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        repository.Products[7].StockQuantity = int.MaxValue;
        repository.Items.Add(new CartItem
        {
            CartItemId = 1,
            CartId = repository.Cart.CartId,
            ProductId = 7,
            Quantity = int.MaxValue
        });
        var service = CreateService(repository, UserRole.Customer);
        var writesBeforeAdd = repository.WriteCalls;

        var exception = await Xunit.Assert.ThrowsAsync<CartQuantityExceedsStockException>(
            () => service.AddItemAsync(new AddCartItemRequest(7, 1), token));

        Xunit.Assert.Equal((long)int.MaxValue + 1, exception.RequestedQuantity);
        Xunit.Assert.Equal(int.MaxValue, exception.StockQuantity);
        Xunit.Assert.Equal(writesBeforeAdd, repository.WriteCalls);
        Xunit.Assert.Equal(int.MaxValue, repository.Items.Single().Quantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task UpdateAndRemoveUnknownCartItemThrowCartItemNotFound()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer);

        await Xunit.Assert.ThrowsAsync<CartItemNotFoundException>(() => service.UpdateQuantityAsync(123, 1, token));
        await Xunit.Assert.ThrowsAsync<CartItemNotFoundException>(() => service.RemoveItemAsync(123, token));
        Xunit.Assert.Equal(0, repository.WriteCalls);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CartKeepsItemsWhenProductBecomesInactiveOrStockFalls()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer);
        var added = await service.AddItemAsync(new AddCartItemRequest(7, 3), token);
        var itemId = added.Items.Single().CartItemId;
        repository.Products[7].IsActive = false;
        repository.Products[7].StockQuantity = 1;

        var cart = await service.GetCartAsync(token);

        Xunit.Assert.Single(cart.Items);
        Xunit.Assert.Equal(itemId, cart.Items[0].CartItemId);
        Xunit.Assert.False(cart.Items[0].IsActive);
        Xunit.Assert.Equal(1, cart.Items[0].StockQuantity);
        Xunit.Assert.Equal(3, cart.Items[0].Quantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task InactiveProductRemainsReadableAndCanBeRemovedWithoutStockLookup()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer);
        var added = await service.AddItemAsync(new AddCartItemRequest(7, 2), token);
        var itemId = added.Items.Single().CartItemId;
        var productLookupsBeforeDelete = repository.ProductLookupCalls;
        repository.Products[7].IsActive = false;
        repository.Products[7].StockQuantity = 0;

        var visible = await service.GetCartAsync(token);
        Xunit.Assert.Single(visible.Items);
        Xunit.Assert.False(visible.Items[0].IsActive);
        Xunit.Assert.Equal(0, visible.Items[0].StockQuantity);

        var removed = await service.RemoveItemAsync(itemId, token);

        Xunit.Assert.Empty(removed.Items);
        Xunit.Assert.Equal(1, repository.RemoveCalls);
        Xunit.Assert.Equal(productLookupsBeforeDelete, repository.ProductLookupCalls);
        Xunit.Assert.Equal(0, repository.Products[7].StockQuantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CartTotalsUseCurrentProductPricesAndEmptyCartTotalIsZero()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        repository.Products.Add(8, NewProduct(8, "Sữa", 12.35m, 10));
        var service = CreateService(repository, UserRole.Customer);

        var empty = await service.GetCartAsync(token);
        Xunit.Assert.Equal(0m, empty.CartTotal);
        await service.AddItemAsync(new AddCartItemRequest(7, 2), token);
        await service.AddItemAsync(new AddCartItemRequest(8, 3), token);
        repository.Products[7].Price = 110m;

        var cart = await service.GetCartAsync(token);

        Xunit.Assert.Equal(220m, cart.Items.Single(item => item.ProductId == 7).LineTotal);
        Xunit.Assert.Equal(37.05m, cart.Items.Single(item => item.ProductId == 8).LineTotal);
        Xunit.Assert.Equal(257.05m, cart.CartTotal);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CartTotalOverflowIsTranslatedToBusinessException()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        const int itemCount = 3700;
        const decimal sqlMaximumPrice = 9999999999999999.99m;
        for (var productId = 1; productId <= itemCount; productId++)
        {
            repository.Products[productId] = NewProduct(productId, "High value", sqlMaximumPrice, int.MaxValue);
            repository.Items.Add(new CartItem
            {
                CartItemId = productId,
                CartId = repository.Cart.CartId,
                ProductId = productId,
                Quantity = int.MaxValue
            });
        }
        var service = CreateService(repository, UserRole.Customer);

        var exception = await Xunit.Assert.ThrowsAsync<CartTotalOverflowException>(() => service.GetCartAsync(token));

        Xunit.Assert.IsType<OverflowException>(exception.InnerException);
        Xunit.Assert.Equal(itemCount, repository.Items.Count);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task ClearRemovesRowsButKeepsCartAndDoesNotChangeStock()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer);
        await service.AddItemAsync(new AddCartItemRequest(7, 2), token);
        var originalCartId = repository.Cart.CartId;
        var originalStock = repository.Products[7].StockQuantity;

        var cleared = await service.ClearCartAsync(token);

        Xunit.Assert.Empty(cleared.Items);
        Xunit.Assert.Equal(0m, cleared.CartTotal);
        Xunit.Assert.Equal(originalCartId, repository.Cart.CartId);
        Xunit.Assert.Equal(originalStock, repository.Products[7].StockQuantity);
        Xunit.Assert.Equal(1, repository.ClearCalls);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task EveryCartOperationIsScopedToCurrentSessionUser()
    {
        var token = Xunit.TestContext.Current.CancellationToken;
        var repository = new FakeCartRepository();
        var service = CreateService(repository, UserRole.Customer, userId: 71);

        await service.GetCartAsync(token);
        await service.AddItemAsync(new AddCartItemRequest(7, 1), token);
        var itemId = repository.Items.Single().CartItemId;
        await service.UpdateQuantityAsync(itemId, 2, token);
        await service.RemoveItemAsync(itemId, token);
        await service.ClearCartAsync(token);

        Xunit.Assert.All(repository.ObservedUserIds, userId => Xunit.Assert.Equal(71, userId));
    }

    private static CartService CreateService(FakeCartRepository repository, UserRole role, int userId = 1)
    {
        var session = new UserSession();
        session.SetUser(new SessionUser(userId, "test-user", "Test User", role));
        return new CartService(repository, session);
    }

    private static Product NewProduct(int id, string name, decimal price, int stock) => new()
    {
        ProductId = id,
        CategoryId = 1,
        Name = name,
        Price = price,
        StockQuantity = stock,
        IsActive = true
    };

    private sealed class FakeCartRepository : ICartRepository
    {
        public CoreCart Cart { get; } = new() { CartId = 420, UserId = 1 };
        public Dictionary<int, Product> Products { get; } = new() { [7] = NewProduct(7, "Cà phê", 100m, 5) };
        public List<CartItem> Items { get; } = [];
        public List<int> ObservedUserIds { get; } = [];
        public int LastUserId { get; private set; }
        public int CallCount { get; private set; }
        public int WriteCalls { get; private set; }
        public int ClearCalls { get; private set; }
        public int UpdateCalls { get; private set; }
        public int RemoveCalls { get; private set; }
        public int ProductLookupCalls { get; private set; }
        private int _nextItemId = 1;

        public Task<CoreCart> GetOrCreateCartAsync(int userId, CancellationToken cancellationToken = default)
        {
            Observe(userId);
            Cart.UserId = userId;
            Cart.CartId = 420 + userId;
            return Task.FromResult(Cart);
        }

        public Task<IReadOnlyList<CartItemDetails>> GetItemsAsync(int userId, CancellationToken cancellationToken = default)
        {
            Observe(userId);
            IReadOnlyList<CartItemDetails> result = Items.Select(item =>
            {
                var product = Products[item.ProductId];
                return new CartItemDetails(item.CartItemId, product.ProductId, product.Name, item.Quantity,
                    product.Price, product.StockQuantity, product.IsActive);
            }).ToArray();
            return Task.FromResult(result);
        }

        public Task<Product?> GetProductAsync(int userId, int productId, CancellationToken cancellationToken = default)
        {
            Observe(userId);
            ProductLookupCalls++;
            Products.TryGetValue(productId, out var product);
            return Task.FromResult(product);
        }

        public Task AddOrIncreaseItemAsync(int userId, int productId, int quantity, CancellationToken cancellationToken = default)
        {
            Observe(userId);
            WriteCalls++;
            var item = Items.FirstOrDefault(existing => existing.ProductId == productId);
            if (item is null) Items.Add(new CartItem { CartItemId = _nextItemId++, CartId = Cart.CartId, ProductId = productId, Quantity = quantity });
            else item.Quantity += quantity;
            return Task.CompletedTask;
        }

        public Task UpdateQuantityAsync(int userId, int cartItemId, int quantity, CancellationToken cancellationToken = default)
        {
            Observe(userId);
            WriteCalls++;
            UpdateCalls++;
            Items.Single(item => item.CartItemId == cartItemId).Quantity = quantity;
            return Task.CompletedTask;
        }

        public Task RemoveItemAsync(int userId, int cartItemId, CancellationToken cancellationToken = default)
        {
            Observe(userId);
            WriteCalls++;
            RemoveCalls++;
            Items.RemoveAll(item => item.CartItemId == cartItemId);
            return Task.CompletedTask;
        }

        public Task ClearItemsAsync(int userId, CancellationToken cancellationToken = default)
        {
            Observe(userId);
            WriteCalls++;
            ClearCalls++;
            Items.Clear();
            return Task.CompletedTask;
        }

        private void Observe(int userId)
        {
            LastUserId = userId;
            CallCount++;
            ObservedUserIds.Add(userId);
        }
    }
}
