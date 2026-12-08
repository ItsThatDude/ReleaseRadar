namespace ReleaseRadar.Core.Sources;

public interface IWatchSource
{
    string Type { get; }

    Task<IReadOnlyList<ReleaseEvent>> CheckAsync(WatchConfiguration config, CancellationToken token);
}