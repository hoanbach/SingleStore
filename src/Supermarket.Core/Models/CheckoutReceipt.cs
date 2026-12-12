namespace Supermarket.Core.Models;

public sealed class CheckoutReceipt
{
    public Order Order { get; }
    public IReadOnlyList<OrderItem> Items { get; }

    public CheckoutReceipt(Order order, IEnumerable<OrderItem> items)
    {
        Order = order ?? throw new ArgumentNullException(nameof(order));
        ArgumentNullException.ThrowIfNull(items);
        Items = Array.AsReadOnly(items.ToArray());
    }
}
