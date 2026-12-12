namespace Supermarket.Core.Exceptions;

public sealed class CheckoutAuthorizationException : UnauthorizedAccessException
{
    public CheckoutAuthorizationException()
        : base("Chỉ khách hàng đang đăng nhập được phép đặt hàng.") { }
}

public sealed class CheckoutCustomerNotFoundException : InvalidOperationException
{
    public CheckoutCustomerNotFoundException(int userId)
        : base($"Không tìm thấy khách hàng có mã {userId}.") { }
}

public sealed class CheckoutValidationException : ArgumentException
{
    public CheckoutValidationException(string message, string paramName)
        : base(message, paramName) { }
}

public sealed class CheckoutCartEmptyException : InvalidOperationException
{
    public CheckoutCartEmptyException()
        : base("Giỏ hàng đang trống, không thể đặt hàng.") { }
}

public sealed class CheckoutSnapshotChangedException : InvalidOperationException
{
    public CheckoutSnapshotChangedException()
        : base("Giỏ hàng hoặc thông tin sản phẩm đã thay đổi. Vui lòng kiểm tra và xác nhận lại.") { }
}

public sealed class CheckoutProductUnavailableException : InvalidOperationException
{
    public CheckoutProductUnavailableException(int productId)
        : base($"Sản phẩm {productId} đã ngừng kinh doanh.") { }
}

public sealed class CheckoutInsufficientStockException : InvalidOperationException
{
    public int ProductId { get; }
    public int RequestedQuantity { get; }
    public int StockQuantity { get; }

    public CheckoutInsufficientStockException(int productId, int requestedQuantity, int stockQuantity)
        : base($"Sản phẩm {productId} không đủ tồn kho. Yêu cầu {requestedQuantity}, hiện có {stockQuantity}.")
    {
        ProductId = productId;
        RequestedQuantity = requestedQuantity;
        StockQuantity = stockQuantity;
    }
}

public sealed class CheckoutPaymentFailedException : InvalidOperationException
{
    public CheckoutPaymentFailedException()
        : base("Thanh toán mô phỏng không thành công. Đơn hàng chưa được tạo.") { }
}

public sealed class CheckoutTotalOverflowException : InvalidOperationException
{
    public CheckoutTotalOverflowException(Exception? innerException = null)
        : base("Tổng tiền vượt giới hạn DECIMAL(18,2).", innerException) { }
}

public sealed class CheckoutConcurrencyException : InvalidOperationException
{
    public CheckoutConcurrencyException()
        : base("Dữ liệu giỏ hàng hoặc tồn kho thay đổi trong khi đặt hàng. Vui lòng thử lại sau khi kiểm tra giỏ.") { }
}

public sealed class CheckoutPersistenceException : InvalidOperationException
{
    public CheckoutPersistenceException(Exception innerException)
        : base("Không thể hoàn tất thao tác đặt hàng trong cơ sở dữ liệu.", innerException) { }
}

public sealed class CheckoutOutcomeUnknownException : InvalidOperationException
{
    public CheckoutOutcomeUnknownException(Exception innerException)
        : base("Chưa xác định được kết quả xác nhận đặt hàng. Vui lòng đối soát trước khi thử lại.", innerException) { }
}
