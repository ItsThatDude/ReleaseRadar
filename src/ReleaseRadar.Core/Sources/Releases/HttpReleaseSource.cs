namespace ReleaseRadar.Core.Sources.Releases;

public abstract class HttpReleaseSource : IReleaseSource
{
    public abstract string Type { get; }
    public IHttpClientFactory HttpClientFactory { get; }

    public HttpReleaseSource(IHttpClientFactory clientFactory)
    {
        HttpClientFactory = clientFactory;
    }

    public abstract Task<IReadOnlyList<ReleaseEvent>> CheckAsync(ReleaseWatchConfiguration config, CancellationToken token);
}