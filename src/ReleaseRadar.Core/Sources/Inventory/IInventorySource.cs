namespace ReleaseRadar.Core.Sources.Inventory;

public interface IInventorySource
{
    string Type { get; }
    
    Task<IReadOnlyList<InventoryVersion>> GetInventoryAsync(InventoryWatchConfiguration config, CancellationToken token);
}