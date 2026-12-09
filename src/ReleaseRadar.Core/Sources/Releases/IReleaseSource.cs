namespace ReleaseRadar.Core.Sources.Releases;

public interface IReleaseSource
{
    string Type { get; }

    Task<IReadOnlyList<ReleaseEvent>> CheckAsync(ReleaseWatchConfiguration config, CancellationToken token);
}