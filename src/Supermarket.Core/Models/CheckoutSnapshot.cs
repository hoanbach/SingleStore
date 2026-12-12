namespace Supermarket.Core.Models;

public sealed class CheckoutSnapshot
{
    public IReadOnlyList<CheckoutSnapshotItem> Items { get; }

    public CheckoutSnapshot(IEnumerable<CheckoutSnapshotItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        Items = Array.AsReadOnly(items.ToArray());
    }
}
