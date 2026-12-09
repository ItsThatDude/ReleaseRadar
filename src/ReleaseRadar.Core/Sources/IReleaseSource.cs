namespace ReleaseRadar.Core.Sources.Watch;

public interface IReleaseSource
{
    string Type { get; }

    Task<IReadOnlyList<ReleaseEvent>> CheckAsync(ReleaseWatchConfiguration config, CancellationToken token);
}