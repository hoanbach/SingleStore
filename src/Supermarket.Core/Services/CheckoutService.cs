using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;

namespace Supermarket.Core.Services;

public sealed class CheckoutService
{
    private const decimal MaxDecimal18Scale2 = 9999999999999999.99m;
    private readonly ICheckoutRepository _repository;
    private readonly IUserSession _session;
    private readonly IPaymentSimulator _paymentSimulator;

    public CheckoutService(ICheckoutRepository repository, IUserSession session, IPaymentSimulator paymentSimulator)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _paymentSimulator = paymentSimulator ?? throw new ArgumentNullException(nameof(paymentSimulator));
    }

    public async Task<CheckoutSnapshotDto> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var userId = RequireCustomerUserId();
        var snapshot = await _repository.GetSnapshotAsync(userId, cancellationToken).ConfigureAwait(false);
        var lines = snapshot.Items.Select(item => new CheckoutSnapshotLineDto(
            item.ProductId,
            item.ProductName,
            item.UnitPrice,
            item.Quantity,
            item.StockQuantity,
            item.IsActive,
            CalculateLineTotal(item.UnitPrice, item.Quantity))).ToArray();

        return new CheckoutSnapshotDto(Array.AsReadOnly(lines), CalculateTotal(snapshot.Items));
    }

    public async Task<CheckoutResultDto> CheckoutAsync(CheckoutRequest request,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCustomerUserId();
        var confirmedRequest = CopyAndValidateRequest(request);
        var currentSnapshot = await _repository.GetSnapshotAsync(userId, cancellationToken).ConfigureAwait(false);

        EnsureSnapshotMatches(confirmedRequest, currentSnapshot);
        EnsureProductsAvailable(currentSnapshot);
        var total = CalculateTotal(currentSnapshot.Items);

        // Mô phỏng thuần cục bộ, không có giao dịch tiền thật. Repository kiểm tra lại snapshot
        // và tồn kho bên trong transaction ngay trước khi ghi.
        if (!await _paymentSimulator.SimulateAsync(total, cancellationToken).ConfigureAwait(false))
            throw new CheckoutPaymentFailedException();

        var receipt = await _repository.CheckoutAsync(userId, confirmedRequest, cancellationToken)
            .ConfigureAwait(false);

        var resultItems = receipt.Items.Select(item =>
            new CheckoutLineDto(item.ProductId, item.ProductNameSnapshot, item.UnitPrice, item.Quantity,
                CalculateLineTotal(item.UnitPrice, item.Quantity))).ToArray();

        return new CheckoutResultDto(
            receipt.Order.OrderId,
            receipt.Order.OrderDate,
            receipt.Order.TotalAmount,
            receipt.Order.Status,
            receipt.Order.PaymentStatus,
            Array.AsReadOnly(resultItems));
    }

    private CheckoutRequest CopyAndValidateRequest(CheckoutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Items is null)
            throw new CheckoutValidationException("Danh sách sản phẩm xác nhận không được null.", nameof(request.Items));
        if (request.Items.Count == 0) throw new CheckoutCartEmptyException();

        var copiedItems = request.Items.ToArray();
        var productIds = new HashSet<int>();
        foreach (var item in copiedItems)
        {
            if (item is null)
                throw new CheckoutValidationException("Dòng xác nhận không được null.", nameof(request.Items));
            if (item.ProductId <= 0)
                throw new CheckoutValidationException("ProductId phải lớn hơn 0.", nameof(request.Items));
            if (string.IsNullOrWhiteSpace(item.ProductName) || item.ProductName.Length > 150)
                throw new CheckoutValidationException("Tên sản phẩm xác nhận không hợp lệ.", nameof(request.Items));
            if (item.UnitPrice < 0 || item.UnitPrice > MaxDecimal18Scale2 ||
                item.UnitPrice * 100m != decimal.Truncate(item.UnitPrice * 100m))
                throw new CheckoutValidationException("Đơn giá phải nằm trong DECIMAL(18,2).", nameof(request.Items));
            if (item.Quantity <= 0)
                throw new CheckoutValidationException("Số lượng phải là số nguyên dương.", nameof(request.Items));
            if (!productIds.Add(item.ProductId))
                throw new CheckoutValidationException("Không được có sản phẩm trùng trong snapshot.", nameof(request.Items));
        }

        return new CheckoutRequest(Array.AsReadOnly(copiedItems));
    }

    private static void EnsureSnapshotMatches(CheckoutRequest request, CheckoutSnapshot current)
    {
        if (current.Items.Count == 0) throw new CheckoutCartEmptyException();
        if (request.Items.Count != current.Items.Count) throw new CheckoutSnapshotChangedException();

        var currentByProductId = current.Items.ToDictionary(item => item.ProductId);
        foreach (var confirmed in request.Items)
        {
            if (!currentByProductId.TryGetValue(confirmed.ProductId, out var actual) ||
                !string.Equals(confirmed.ProductName, actual.ProductName, StringComparison.Ordinal) ||
                confirmed.UnitPrice != actual.UnitPrice ||
                confirmed.Quantity != actual.Quantity)
            {
                throw new CheckoutSnapshotChangedException();
            }
        }
    }

    private static void EnsureProductsAvailable(CheckoutSnapshot snapshot)
    {
        foreach (var item in snapshot.Items)
        {
            if (!item.IsActive) throw new CheckoutProductUnavailableException(item.ProductId);
            if (item.Quantity > item.StockQuantity)
                throw new CheckoutInsufficientStockException(item.ProductId, item.Quantity, item.StockQuantity);
        }
    }

    private static decimal CalculateTotal(IEnumerable<CheckoutSnapshotItem> items)
    {
        decimal total = 0;
        try
        {
            foreach (var item in items)
            {
                total = checked(total + CalculateLineTotal(item.UnitPrice, item.Quantity));
                if (total > MaxDecimal18Scale2) throw new CheckoutTotalOverflowException();
            }
        }
        catch (OverflowException exception)
        {
            throw new CheckoutTotalOverflowException(exception);
        }

        return total;
    }

    private static decimal CalculateLineTotal(decimal unitPrice, int quantity)
    {
        try
        {
            var lineTotal = checked(unitPrice * quantity);
            if (lineTotal > MaxDecimal18Scale2) throw new CheckoutTotalOverflowException();
            return lineTotal;
        }
        catch (OverflowException exception)
        {
            throw new CheckoutTotalOverflowException(exception);
        }
    }

    private int RequireCustomerUserId()
    {
        var user = _session.CurrentUser;
        if (user is null || user.Role != UserRole.Customer || user.UserId <= 0)
            throw new CheckoutAuthorizationException();
        return user.UserId;
    }
}
