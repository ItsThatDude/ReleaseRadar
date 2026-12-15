namespace ReleaseRadar.Core.Sources.Releases;

public interface IReleaseSource
{
    string Type { get; }

    Task<IReadOnlyList<Release>> CheckAsync(ReleaseWatchConfiguration config, CancellationToken token);
}