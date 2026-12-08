namespace ReleaseRadar.Core.Sources;

public interface IInventorySource
{
    string Type { get; }
    
    Task<IReadOnlyList<ReleaseEvent>> GetInventoryAsync(WatchConfiguration config, CancellationToken token);
}