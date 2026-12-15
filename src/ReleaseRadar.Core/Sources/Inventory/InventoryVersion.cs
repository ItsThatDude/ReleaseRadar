using ReleaseRadar.Core;

namespace ReleaseRadar.Core.Sources.Inventory;

public class InventoryVersion : Entity<Guid>
{
    /// The image (or component) this version belongs to, e.g. "nginx".
    public string Name { get; set; } = default!;

    public string Version { get; set; } = default!;

    /// When this inventory item was first observed for the watch.
    public DateTimeOffset DetectedAt { get; set; }

    /// The <see cref="InventoryWatchConfiguration"/> that produced this entry.
    public Guid SourceId { get; set; } = default!;
}
