using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;

namespace Supermarket.Core.Services;

public sealed class CartService
{
    private readonly ICartRepository _carts;
    private readonly IUserSession _session;

    public CartService(ICartRepository carts, IUserSession session)
    {
        _carts = carts ?? throw new ArgumentNullException(nameof(carts));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public async Task<CartDto> GetCartAsync(CancellationToken cancellationToken = default)
    {
        var userId = RequireCustomerUserId();
        var cart = await _carts.GetOrCreateCartAsync(userId, cancellationToken).ConfigureAwait(false);
        var items = await _carts.GetItemsAsync(userId, cancellationToken).ConfigureAwait(false);
        return MapCart(cart.CartId, items);
    }

    public async Task<CartDto> AddItemAsync(AddCartItemRequest request, CancellationToken cancellationToken = default)
    {
        var userId = RequireCustomerUserId();
        ArgumentNullException.ThrowIfNull(request);
        if (request.ProductId <= 0) throw new CartValidationException("ProductId phải lớn hơn 0.", nameof(request.ProductId));
        if (request.Quantity <= 0) throw new CartValidationException("Số lượng thêm phải lớn hơn 0.", nameof(request.Quantity));

        var product = await _carts.GetProductAsync(userId, request.ProductId, cancellationToken).ConfigureAwait(false)
            ?? throw new CartProductNotFoundException(request.ProductId);
        EnsureAvailable(product);

        var items = await _carts.GetItemsAsync(userId, cancellationToken).ConfigureAwait(false);
        var existing = items.FirstOrDefault(item => item.ProductId == request.ProductId);
        var requestedTotal = (long)(existing?.Quantity ?? 0) + request.Quantity;
        EnsureWithinStock(product.ProductId, requestedTotal, product.StockQuantity);

        // Repository gộp dòng trùng; cập nhật giỏ không giữ chỗ hoặc trừ tồn kho.
        await _carts.AddOrIncreaseItemAsync(userId, request.ProductId, request.Quantity, cancellationToken).ConfigureAwait(false);
        return await GetCartAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<CartDto> UpdateQuantityAsync(int cartItemId, int quantity, CancellationToken cancellationToken = default)
    {
        var userId = RequireCustomerUserId();
        ValidateCartItemId(cartItemId);
        if (quantity < 0) throw new CartValidationException("Số lượng không được âm.", nameof(quantity));

        var item = await FindItemAsync(userId, cartItemId, cancellationToken).ConfigureAwait(false);
        if (quantity == 0)
        {
            await _carts.RemoveItemAsync(userId, cartItemId, cancellationToken).ConfigureAwait(false);
            return await GetCartAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!item.IsActive) throw new ProductUnavailableException(item.ProductId);
        EnsureWithinStock(item.ProductId, quantity, item.StockQuantity);
        await _carts.UpdateQuantityAsync(userId, cartItemId, quantity, cancellationToken).ConfigureAwait(false);
        return await GetCartAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<CartDto> RemoveItemAsync(int cartItemId, CancellationToken cancellationToken = default)
    {
        var userId = RequireCustomerUserId();
        ValidateCartItemId(cartItemId);
        _ = await FindItemAsync(userId, cartItemId, cancellationToken).ConfigureAwait(false);
        await _carts.RemoveItemAsync(userId, cartItemId, cancellationToken).ConfigureAwait(false);
        return await GetCartAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<CartDto> ClearCartAsync(CancellationToken cancellationToken = default)
    {
        var userId = RequireCustomerUserId();
        await _carts.GetOrCreateCartAsync(userId, cancellationToken).ConfigureAwait(false);
        await _carts.ClearItemsAsync(userId, cancellationToken).ConfigureAwait(false);
        return await GetCartAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<CartItemDetails> FindItemAsync(int userId, int cartItemId, CancellationToken cancellationToken)
    {
        var items = await _carts.GetItemsAsync(userId, cancellationToken).ConfigureAwait(false);
        return items.FirstOrDefault(item => item.CartItemId == cartItemId)
            ?? throw new CartItemNotFoundException(cartItemId);
    }

    private int RequireCustomerUserId()
    {
        var user = _session.CurrentUser;
        if (user is null || user.Role != UserRole.Customer || user.UserId <= 0)
            throw new CartAuthorizationException();
        return user.UserId;
    }

    private static CartDto MapCart(int cartId, IReadOnlyList<CartItemDetails> items)
    {
        try
        {
            var mappedItems = items.Select(item => new CartItemDto(
                item.CartItemId,
                item.ProductId,
                item.ProductName,
                item.Quantity,
                item.UnitPrice,
                item.StockQuantity,
                item.IsActive,
                item.UnitPrice * item.Quantity)).ToArray();

            return new CartDto(cartId, mappedItems, mappedItems.Sum(item => item.LineTotal));
        }
        catch (OverflowException exception)
        {
            throw new CartTotalOverflowException(exception);
        }
    }

    private static void EnsureAvailable(Product product)
    {
        if (!product.IsActive) throw new ProductUnavailableException(product.ProductId);
    }

    private static void EnsureWithinStock(int productId, long quantity, int stockQuantity)
    {
        if (quantity > stockQuantity)
            throw new CartQuantityExceedsStockException(productId, quantity, stockQuantity);
    }

    private static void ValidateCartItemId(int cartItemId)
    {
        if (cartItemId <= 0) throw new CartValidationException("CartItemId phải lớn hơn 0.", nameof(cartItemId));
    }
}
