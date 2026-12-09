using ReleaseRadar.Core;

namespace ReleaseRadar.Core.Sources.Inventory;

public class InventoryVersion
{
    public string Name { get; set; } = default!;
    public string Version { get; set; } = default!;

    public Guid SourceId { get; set; } = default!;
}