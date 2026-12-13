using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;

namespace Supermarket.Core.Interfaces;

public interface IOrderRepository
{
    /// <summary>Tìm kiếm danh sách đơn hàng cho Admin theo tiêu chí lọc.</summary>
    Task<IReadOnlyList<OrderSummaryDto>> SearchAsync(OrderSearchCriteria criteria,
        CancellationToken cancellationToken = default);

    /// <summary>Lấy lịch sử đơn hàng thuộc về Customer có UserId tương ứng.</summary>
    Task<IReadOnlyList<OrderSummaryDto>> GetByUserIdAsync(int userId, OrderSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lấy chi tiết đơn hàng từ snapshot đã lưu. Khi requiredUserId có giá trị, chỉ trả về
    /// nếu đơn hàng thuộc đúng tài khoản đó.
    /// </summary>
    Task<OrderDetailDto?> GetDetailByIdAsync(int orderId, int? requiredUserId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cập nhật trạng thái đơn hàng có điều kiện theo expectedCurrentStatus để chống cập nhật đồng thời.
    /// </summary>
    Task<OrderStatusUpdateResult> UpdateStatusAsync(int orderId, OrderStatus expectedCurrentStatus,
        OrderStatus newStatus, CancellationToken cancellationToken = default);
}
