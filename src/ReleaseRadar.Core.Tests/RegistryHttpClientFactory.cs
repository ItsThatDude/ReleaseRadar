using System.Net;
using System.Net.Http;
using System.Text;

namespace ReleaseRadar.Core.Tests;

// Answers the way a registry that needs a token does, so the exchange a `WWW-Authenticate` challenge describes
// and the tree of answers that follows it can be watched without a network: it challenges anything it is asked
// about until a request carries an `Authorization` header, hands out a token at the endpoint that challenge
// names, answers a manifest by name and a platform by digest, answers a config blob as a blob comes in - with no
// JSON content type - and records every request it was asked about, in the order it was asked, with the header
// each named. What it challenges with, what the token endpoint answers with, and where among those answers a
// created date sits are left open because registries and builders differ in exactly those places.
public class RegistryHttpClientFactory : IHttpClientFactory
{
    // The requests a `ghcr.io` + `org/image` watch makes: the tag list, the token the challenge names, the tag
    // list again with that token, the manifest of every version the watch kept, and below that the platform
    // manifest and the config blob of a version whose manifest carried no date - `service` and `scope` travel
    // as the query ghcr.io asked for.
    public const string TagsUrl = "https://ghcr.io/v2/org/image/tags/list";
    public const string TokenUrl = "https://ghcr.io/token?service=ghcr.io&scope=repository%3Aorg%2Fimage%3Apull";

    public static string ManifestUrl(string @reference)
    {
        return $"https://ghcr.io/v2/org/image/manifests/{@reference}";
    }

    // One platform of an index, and the config that platform's manifest names: both asked about by the digest
    // the answer above them gave, which is what a source that remembers a date can be watched re-asking for
    // one or not.
    public const string ChildUrl = "https://ghcr.io/v2/org/image/manifests/sha256:child";
    public const string BlobUrl = "https://ghcr.io/v2/org/image/blobs/sha256:config";

    public RegistryHttpClientFactory()
    {
        // The exchange ghcr.io describes for an image anyone may pull: the realm is its own `token` endpoint,
        // the service is the registry, and the scope is `pull` on the image the request was about.
        Challenge = "Bearer realm=\"https://ghcr.io/token\",service=\"ghcr.io\",scope=\"repository:org/image:pull\"";
    }

    // The challenge to answer a request with. Left null, the registry needs nothing: it answers the request
    // outright, the way a registry that does no token exchange does.
    public string? Challenge { get; set; }

    // What the token endpoint answers with: its status, and the body it answers with.
    public HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;
    public string TokenBody { get; set; } = "{\"token\":\"ghcr-token\"}";

    // The tags a registry answers with for the image the watch tracks: versions, names nobody wrote as one
    // (`latest`, `1-alpine`), and a pre-release.
    public string TagsBody { get; set; } = "{\"name\":\"org/image\",\"tags\":[\"1.29.0\",\"latest\",\"1-alpine\",\"2.0.0\",\"2.1.0-rc1\"]}";

    // The manifest a name asks for, answered as a registry answers it: as the index of platforms its tag names,
    // annotated with the date the image was built - the answer a builder that writes annotations gives, and the
    // rare one. The platform it names is the one a source that found no date here would go on to ask about.
    public string ManifestBody { get; set; } =
        "{\"mediaType\":\"application/vnd.oci.image.index.v1+json\",\"annotations\":{\"org.opencontainers.image.created\":\"2026-05-30T14:53:26Z\"},\"manifests\":[{\"digest\":\"sha256:child\",\"platform\":{\"os\":\"linux\",\"architecture\":\"amd64\"}}]}";

    // The manifest of the platform an index names by digest: as most registries answer it, with no annotations
    // at all, and a config blob for the date to be read from. Left empty, this registry hands out no manifest
    // under that digest either.
    public string ChildManifestBody { get; set; } =
        "{\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\",\"config\":{\"mediaType\":\"application/vnd.oci.image.config.v1+json\",\"digest\":\"sha256:config\",\"size\":930}}";

    // The config blob a manifest names, with the instant that image was built - the date almost every builder
    // writes, and the reason a source that found no annotation reads one level down.
    public string BlobBody { get; set; } = "{\"created\":\"2026-04-14T09:41:07Z\",\"architecture\":\"amd64\",\"os\":\"linux\"}";

    // The status to answer a manifest request, or a blob request, with. A registry that will not describe its
    // images at all - or will not do it to a token fetched for `pull` - is what these are there for.
    public HttpStatusCode ManifestStatus { get; set; } = HttpStatusCode.OK;
    public HttpStatusCode BlobStatus { get; set; } = HttpStatusCode.OK;

    // The tag list, and whether this registry will answer it at all: a registry whose budget is spent says so
    // here as anywhere else, and what the source then owes its watch is the queue rather than a version it lost
    // (see `OciReleaseSource`).
    public HttpStatusCode TagsStatus { get; set; } = HttpStatusCode.OK;

    // What a registry says about its own budget, carried by every answer this fake gives: `Retry-After` on the
    // refusal, `X-RateLimit-Remaining` and `X-RateLimit-Reset` on an answer that is running out. Left empty, the
    // registry says nothing about itself, which is the case a source has to guess about.
    public Dictionary<string, string[]> Headers { get; set; } = [];

    // The digest a registry names the content it hands out, which is what a date read of that content is kept
    // against. Left unset, the answer is named after the reference asked with (`sha256-<tag>`, or a request that
    // already named a digest named by that digest), the way one answer's digest becomes the next request's
    // reference. Set, it is how this fake says two names are the same content, or that one name is no longer.
    public string? DigestHeader { get; set; }

    // What was asked for, in order: the URL, the `Authorization` header it carried, if it carried one, and the
    // media types it named, if it named any.
    public record Request(string Url, string? Authorization, string? Accept = null);

    public List<Request> Asked { get; } = new();

    // The manifests and the blobs this watch was asked about, in the order it was asked: which versions a scan
    // read a date of, and which of those reads a scan that already knew the date skipped.
    public List<string> Manifests { get; } = new();
    public List<string> Blobs { get; } = new();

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

            // A request names the media types it can read, or names nothing at all: recorded as the whole `Accept`
            // header, which for a manifest is the one thing that tells a registry which kind of manifest to
            // hand out, and the thing `*/*` does not do. A header naming several types comes back as several
            // values, so it is put back as it was asked for.
            string? accept = null;

            if (request.Headers.TryGetValues("Accept", out var values))
            {
                accept = string.Join(", ", values);
            }

            registry.Asked.Add(new Request(url, authorization, accept));

            var response = new HttpResponseMessage(HttpStatusCode.OK);

            // What this registry publishes about its own budget travels with every answer it gives, which is
            // how a source learns a window is spent before a refusal says so.
            foreach (var (name, written) in registry.Headers)
            {
                foreach (var value in written)
                {
                    response.Headers.Add(name, value);
                }
            }

            if (IsTagList(url) || IsManifest(url) || IsBlob(url))
            {
                if (registry.Challenge != null && request.Headers.Authorization == null)
                {
                    // A registry that is not given what it asked for answers with the challenge and nothing else.
                    response.StatusCode = HttpStatusCode.Unauthorized;
                    response.Headers.Add("WWW-Authenticate", registry.Challenge);
                    response.Content = new StringContent("{\"errors\":[{\"code\":\"UNAUTHORIZED\"}]}", Encoding.UTF8, "application/json");

                    return response;
                }

                // The digest a registry names the content it hands out, and what a date read of that content is
                // worth keeping against. Named after the reference asked with rather than after the body, since
                // what a test changes with `ManifestBody` is the answer, not the name of the thing being named -
                // and a reference already written as a digest is the digest of what it names.
                response.Headers.Add("Docker-Content-Digest", registry.DigestHeader ?? DigestOf(url));

                if (IsTagList(url))
                {
                    // A registry that is asked for tags and will not answer for them - whose budget is spent, or
                    // whose image is no longer public - is answered here rather than with a tag list nobody
                    // asked for.
                    response.StatusCode = registry.TagsStatus;
                    response.Content = new StringContent(registry.TagsBody, Encoding.UTF8, "application/json");

                    return response;
                }

                if (IsManifest(url))
                {
                    registry.Manifests.Add(url);

                    // Asked by digest, this is a platform of an index rather than a version's manifest, and is
                    // answered as such: which of the two answers a date sits in is what most of these tests are
                    // about.
                    var body = AskedByDigest(url) ? registry.ChildManifestBody : registry.ManifestBody;

                    if (string.IsNullOrEmpty(body))
                    {
                        // The answer of a registry that has no manifest under that name - the way a tag it stopped
                        // keeping, or an image it will not describe, is answered.
                        response.StatusCode = HttpStatusCode.NotFound;
                        response.Content = new StringContent("{\"errors\":[{\"code\":\"MANIFEST_UNKNOWN\"}]}", Encoding.UTF8, "application/json");

                        return response;
                    }

                    response.StatusCode = registry.ManifestStatus;
                    response.Content = new StringContent(body, Encoding.UTF8, "application/vnd.oci.image.index.v1+json");

                    return response;
                }

                registry.Blobs.Add(url);

                if (string.IsNullOrEmpty(registry.BlobBody))
                {
                    // The answer of a registry that has no blob under that digest.
                    response.StatusCode = HttpStatusCode.NotFound;
                    response.Content = new StringContent("{\"errors\":[{\"code\":\"BLOB_UNKNOWN\"}]}", Encoding.UTF8, "application/json");

                    return response;
                }

                // A blob comes back with the media type it was pushed with, and a registry that has no idea what
                // is inside a blob answers it as bytes: this is why a source reading a config blob cannot ask its
                // HTTP client to read the answer as JSON.
                response.StatusCode = registry.BlobStatus;
                response.Content = new StringContent(registry.BlobBody, Encoding.UTF8, "application/octet-stream");

                return response;
            }

            // The only other thing a watch asks a registry about is the token its challenge named.
            response.StatusCode = registry.TokenStatus;
            response.Content = new StringContent(registry.TokenBody, Encoding.UTF8, "application/json");

            return response;
        }

        // A watch asks a registry for an image's tags, about the manifests of its versions and of the platforms
        // they name, and about the config blob one of those manifests names, and asks that registry for a token:
        // the tag list is anything ending in `/tags/list`, a manifest anything carrying `/manifests/`, a blob
        // anything carrying `/blobs/`, and anything else is the token endpoint a challenge named.
        private static bool IsTagList(string url)
        {
            return url.EndsWith("/tags/list", StringComparison.Ordinal);
        }

        private static bool IsManifest(string url)
        {
            return url.Contains("/manifests/", StringComparison.Ordinal);
        }

        private static bool IsBlob(string url)
        {
            return url.Contains("/blobs/", StringComparison.Ordinal);
        }

        // Asked with a digest rather than with a name: what a registry hands out as `Docker-Content-Digest` for
        // one answer is spelled this way for the next request.
        private static bool AskedByDigest(string url)
        {
            return url.Split('/').Last().Contains(":", StringComparison.Ordinal);
        }

        private static string DigestOf(string url)
        {
            var named = url.Split('/').Last();

            return named.Contains(":", StringComparison.Ordinal) ? named : $"sha256-{named}";
        }
    }
}
