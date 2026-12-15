using ReleaseRadar.Core.Sources.Inventory;

namespace ReleaseRadar.Shared;

/// Wire/UI shape for an observed inventory entry (an image and the version in use).
public record InventoryVersionView(
    Guid EntryId,
    Guid WatchId,
    string WatchName,
    string Name,
    string Version,
    DateTimeOffset DetectedAt);
