using System.Net.Http.Json;

namespace ReleaseRadar.Core.Tests;

public interface IHttpClientWrapper
{
    Task<T?> GetFromJsonAsync<T>(string? url, CancellationToken cancellationToken);
}

public class HttpClientWrapper : IHttpClientWrapper
{
    private readonly HttpClient _httpClient;

    public HttpClientWrapper(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<T?> GetFromJsonAsync<T>(string? url, CancellationToken cancellationToken)
    {
        return await _httpClient.GetFromJsonAsync<T>(url, cancellationToken);
    }
}