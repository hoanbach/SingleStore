namespace Supermarket.Core.Exceptions;

public sealed class CatalogEntityNotFoundException : InvalidOperationException
{
    public CatalogEntityNotFoundException(string entityName, int id)
        : base($"Không tìm thấy {entityName} có mã {id}.") { }
}

public sealed class DuplicateCategoryNameException : InvalidOperationException
{
    public DuplicateCategoryNameException(string name) : base($"Danh mục '{name}' đã tồn tại.") { }
}

public sealed class CategoryInUseException : InvalidOperationException
{
    public CategoryInUseException(int id) : base($"Không thể xóa danh mục {id} vì đang có sản phẩm tham chiếu.") { }
}

public sealed class CatalogConstraintException : InvalidOperationException
{
    public CatalogConstraintException(string message, Exception? innerException = null) : base(message, innerException) { }
}

public sealed class ProductStockConflictException : InvalidOperationException
{
    public ProductStockConflictException(int id)
        : base($"Tồn kho sản phẩm {id} đã thay đổi. Hãy tải lại dữ liệu trước khi đặt tồn tuyệt đối.") { }
}

public sealed class InsufficientStockException : InvalidOperationException
{
    public InsufficientStockException(int id) : base($"Không thể giảm tồn kho sản phẩm {id} xuống dưới 0.") { }
}

public sealed class StockQuantityOutOfRangeException : InvalidOperationException
{
    public StockQuantityOutOfRangeException(int id)
        : base($"Tồn kho sản phẩm {id} vượt giới hạn kiểu INT trong SQL Server.") { }
}

public sealed class AdminAuthorizationException : UnauthorizedAccessException
{
    public AdminAuthorizationException() : base("Chỉ Admin được thực hiện thao tác quản trị danh mục.") { }
}
