using ReleaseRadar.Core;

namespace ReleaseRadar.Core.Sources.Inventory;

public class InventoryWatchConfiguration : Entity
{
    public string Name { get; set; } = default!;

    public string Type { get; set; } = default!;

    public Dictionary<string, string> Parameters { get; set; } = new();
}