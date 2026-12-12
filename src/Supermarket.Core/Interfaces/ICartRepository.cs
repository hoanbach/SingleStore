using Supermarket.Core.Models;

namespace Supermarket.Core.Interfaces;

// Mọi thao tác nhận userId tường minh và chỉ đọc/ghi Cart thuộc User đó.
public interface ICartRepository
{
    /// <summary>Lấy hoặc tạo Cart thuộc UserId được cung cấp.</summary>
    Task<Cart> GetOrCreateCartAsync(int userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Trả tất cả CartItems của User, kể cả Product inactive hoặc Quantity lớn hơn Stock hiện tại.
    /// Không tự lọc hay xóa các dòng này.
    /// </summary>
    Task<IReadOnlyList<CartItemDetails>> GetItemsAsync(int userId, CancellationToken cancellationToken = default);

    /// <summary>Lấy Product theo mã; mọi truy cập Cart liên quan vẫn phải được scope theo UserId.</summary>
    Task<Product?> GetProductAsync(int userId, int productId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Thêm Product mới vào Cart hoặc cộng Quantity vào dòng hiện có. Thao tác phải được scope theo UserId
    /// và bảo đảm tại thời điểm ghi Product còn tồn tại, đang Active, tổng Quantity không vượt Stock,
    /// không tạo dòng Product trùng trong cùng Cart và không để các điều kiện này bị phá vỡ bởi request đồng thời.
    /// Báo CartProductNotFoundException, ProductUnavailableException hoặc CartQuantityExceedsStockException
    /// tương ứng khi điều kiện không còn đúng.
    /// </summary>
    Task AddOrIncreaseItemAsync(int userId, int productId, int quantity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cập nhật Quantity dương cho CartItem thuộc Cart của User. Tại thời điểm ghi phải xác nhận dòng còn thuộc
    /// User, Product tồn tại và Active, và Quantity không vượt Stock hiện tại. Nếu điều kiện không còn đúng,
    /// từ chối cập nhật bằng CartItemNotFoundException, CartProductNotFoundException,
    /// ProductUnavailableException hoặc CartQuantityExceedsStockException. Quantity bằng 0 không dùng method này;
    /// Service chuyển trường hợp đó sang RemoveItemAsync.
    /// </summary>
    Task UpdateQuantityAsync(int userId, int cartItemId, int quantity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Xóa CartItem thuộc Cart của User mà không kiểm tra trạng thái hoặc Stock của Product.
    /// Nếu dòng không tồn tại hoặc không thuộc User, báo CartItemNotFoundException.
    /// </summary>
    Task RemoveItemAsync(int userId, int cartItemId, CancellationToken cancellationToken = default);

    /// <summary>Chỉ xóa CartItems thuộc Cart của User; không xóa Cart và không thay đổi Stock.</summary>
    Task ClearItemsAsync(int userId, CancellationToken cancellationToken = default);
}
