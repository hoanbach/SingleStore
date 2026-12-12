namespace Supermarket.Core.Exceptions;

public sealed class CartAuthorizationException : UnauthorizedAccessException
{
    public CartAuthorizationException() : base("Chỉ khách hàng đang đăng nhập được thao tác giỏ hàng.") { }
}

public sealed class CartProductNotFoundException : InvalidOperationException
{
    public CartProductNotFoundException(int productId) : base($"Không tìm thấy sản phẩm có mã {productId}.") { }
}

public sealed class ProductUnavailableException : InvalidOperationException
{
    public ProductUnavailableException(int productId) : base($"Sản phẩm {productId} đã ngừng kinh doanh.") { }
}

public sealed class CartItemNotFoundException : InvalidOperationException
{
    public CartItemNotFoundException(int cartItemId) : base($"Không tìm thấy dòng giỏ hàng có mã {cartItemId}.") { }
}

public sealed class CartQuantityExceedsStockException : InvalidOperationException
{
    public int ProductId { get; }
    public long RequestedQuantity { get; }
    public int StockQuantity { get; }

    public CartQuantityExceedsStockException(int productId, long requestedQuantity, int stockQuantity)
        : base($"Số lượng yêu cầu ({requestedQuantity}) của sản phẩm {productId} vượt tồn kho hiện tại ({stockQuantity}).")
    {
        ProductId = productId;
        RequestedQuantity = requestedQuantity;
        StockQuantity = stockQuantity;
    }
}

public sealed class CartTotalOverflowException : InvalidOperationException
{
    public CartTotalOverflowException(Exception innerException)
        : base("Không thể biểu diễn tổng tiền giỏ hàng trong kiểu decimal.", innerException) { }
}

public sealed class CartValidationException : ArgumentException
{
    public CartValidationException(string message, string paramName) : base(message, paramName) { }
}
