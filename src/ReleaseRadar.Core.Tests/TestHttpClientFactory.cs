using System.Net.Http;

namespace ReleaseRadar.Core.Tests;

public class TestHttpClientFactory : IHttpClientFactory
{
    public HttpClient CreateClient(string name)
    {
        return new HttpClient();
    }
}