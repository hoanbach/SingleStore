using Supermarket.Core.Interfaces;

namespace Supermarket.Core.Services;

/// <summary>
/// Local MVP payment simulation. It never contacts a payment provider.
/// </summary>
public sealed class SuccessfulPaymentSimulator : IPaymentSimulator
{
    public Task<bool> SimulateAsync(decimal amount, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        return Task.FromResult(true);
    }
}
