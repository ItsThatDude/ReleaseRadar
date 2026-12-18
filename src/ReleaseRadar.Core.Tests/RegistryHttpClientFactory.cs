using System.Net;
using System.Net.Http;
using System.Text;

namespace ReleaseRadar.Core.Tests;

// Answers the way a registry that needs a token does, so the exchange a `WWW-Authenticate` challenge describes
// can be watched without a network: it challenges the tag list until a request carries an `Authorization`
// header, hands out a token at the endpoint that challenge names, and records every request it was asked
// about, in the order it was asked. What it challenges with and what the token endpoint answers with are left
// open because registries differ in exactly those two places.
public class RegistryHttpClientFactory : IHttpClientFactory
{
    // The two requests a `ghcr.io` + `org/image` watch makes, which is what the tests below configure: the
    // tag list, and the token the challenge names - `service` and `scope` as the query ghcr.io asked for.
    public const string TagsUrl = "https://ghcr.io/v2/org/image/tags/list";
    public const string TokenUrl = "https://ghcr.io/token?service=ghcr.io&scope=repository%3Aorg%2Fimage%3Apull";

    public RegistryHttpClientFactory()
    {
        // The exchange ghcr.io describes for an image anyone may pull: the realm is its own `token` endpoint,
        // the service is the registry, and the scope is `pull` on the image the request was about.
        Challenge = "Bearer realm=\"https://ghcr.io/token\",service=\"ghcr.io\",scope=\"repository:org/image:pull\"";
    }

    // The challenge to answer a tag list request with. Left null, the registry needs nothing: it answers the
    // request outright, the way a registry that does no token exchange does.
    public string? Challenge { get; set; }

    // What the token endpoint answers with: its status, and the body it answers with.
    public HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;
    public string TokenBody { get; set; } = "{\"token\":\"ghcr-token\"}";

    // The tags a registry answers with for the image the watch tracks: versions, names nobody wrote as one
    // (`latest`, `1-alpine`), and a pre-release.
    public string TagsBody { get; set; } = "{\"name\":\"org/image\",\"tags\":[\"1.29.0\",\"latest\",\"1-alpine\",\"2.0.0\",\"2.1.0-rc1\"]}";

    // What was asked for, in order: the URL, and the `Authorization` header it carried, if it carried one.
    public record Request(string Url, string? Authorization);

    public List<Request> Asked { get; } = new();

    public HttpClient CreateClient(string name)
    {
        return new HttpClient(new RegistryHandler(this));
    }

    private class RegistryHandler : HttpClientHandler
    {
        private readonly RegistryHttpClientFactory registry;

        public RegistryHandler(RegistryHttpClientFactory registry)
        {
            this.registry = registry;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var url = request.RequestUri?.ToString() ?? string.Empty;
            var authorization = request.Headers.Authorization is null
                ? null
                : $"{request.Headers.Authorization.Scheme} {request.Headers.Authorization.Parameter}";

            registry.Asked.Add(new Request(url, authorization));

            var response = new HttpResponseMessage(HttpStatusCode.OK);

            if (IsTagList(url))
            {
                if (registry.Challenge != null && request.Headers.Authorization == null)
                {
                    // A registry that is not given what it asked for answers with the challenge and nothing else.
                    response.StatusCode = HttpStatusCode.Unauthorized;
                    response.Headers.Add("WWW-Authenticate", registry.Challenge);
                    response.Content = new StringContent("{\"errors\":[{\"code\":\"UNAUTHORIZED\"}]}", Encoding.UTF8, "application/json");
                }
                else
                {
                    response.Content = new StringContent(registry.TagsBody, Encoding.UTF8, "application/json");
                }
            }
            else
            {
                // The only other thing a watch asks a registry about is the token its challenge named.
                response.StatusCode = registry.TokenStatus;
                response.Content = new StringContent(registry.TokenBody, Encoding.UTF8, "application/json");
            }

            return response;
        }

        // A watch asks a registry for an image's tags, and asks that registry for a token: the tag list is
        // anything ending in `/tags/list`, and anything else is the token endpoint a challenge named.
        private static bool IsTagList(string url)
        {
            return url.EndsWith("/tags/list", StringComparison.Ordinal);
        }
    }
}
