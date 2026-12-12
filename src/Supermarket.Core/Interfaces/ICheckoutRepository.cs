using Supermarket.Core.DTOs;
using Supermarket.Core.Models;

namespace Supermarket.Core.Interfaces;

public interface ICheckoutRepository
{
    Task<CheckoutSnapshot> GetSnapshotAsync(int userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Re-reads and verifies the confirmed cart in one transaction before creating the order,
    /// decrementing stock and removing its cart rows.
    /// </summary>
    Task<CheckoutReceipt> CheckoutAsync(int userId, CheckoutRequest request,
        CancellationToken cancellationToken = default);
}
