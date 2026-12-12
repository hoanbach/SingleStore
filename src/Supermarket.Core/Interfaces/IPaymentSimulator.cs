namespace Supermarket.Core.Interfaces;

public interface IPaymentSimulator
{
    Task<bool> SimulateAsync(decimal amount, CancellationToken cancellationToken = default);
}
