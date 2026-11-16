using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Resourcefull.EntityFramework;

/// <summary>
/// Compares metadata by its entries rather than by reference, so a change made in place to a tracked entity's metadata
/// is saved.
/// </summary>
internal class MetadataComparer() : ValueComparer<IDictionary<string, string>?>(
    (left, right) => AreEqual(left, right), metadata => HashOf(metadata), metadata => Copy(metadata))
{
    private static bool AreEqual(IDictionary<string, string>? left, IDictionary<string, string>? right) =>
        left is null || right is null
            ? left == right
            : left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out string? value) && value == entry.Value);

    // Combined with XOR so entry order doesn't affect the hash, just as it doesn't affect equality.
    private static int HashOf(IDictionary<string, string>? metadata) =>
        metadata?.Aggregate(0, (hash, entry) => hash ^ HashCode.Combine(entry.Key, entry.Value)) ?? 0;

    private static IDictionary<string, string>? Copy(IDictionary<string, string>? metadata) =>
        metadata is null ? null : new Dictionary<string, string>(metadata);
}
