namespace ReleaseRadar.Core.Sources;

public abstract class HttpWatchSource : IWatchSource
{
    public abstract string Type { get; }
    public IHttpClientFactory HttpClientFactory { get; }

    public HttpWatchSource(IHttpClientFactory clientFactory)
    {
        HttpClientFactory = clientFactory;
    }

    public abstract Task<IReadOnlyList<ReleaseEvent>> CheckAsync(WatchConfiguration config, CancellationToken token);
}