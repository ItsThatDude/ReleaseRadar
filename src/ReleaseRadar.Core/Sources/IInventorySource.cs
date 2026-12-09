namespace ReleaseRadar.Core.Sources.Inventory;

public interface IInventorySource
{
    string Type { get; }
    
    Task<IReadOnlyList<ReleaseEvent>> GetInventoryAsync(ReleaseWatchConfiguration config, CancellationToken token);
}