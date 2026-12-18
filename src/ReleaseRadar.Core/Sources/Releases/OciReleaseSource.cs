using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ReleaseRadar.Core.Sources.Releases;

public class OciReleaseSource : HttpReleaseSource
{
    // The type name a watch uses to pick this source. Its parameters are declared in OciReleaseParameters,
    // which is marked with this name: a scan reads the keys through that class, and so does the form, and
    // the watches an inventory scan creates for the images it observes (see OciReleaseWatches).
    public const string TypeName = "oci";

    public override string Type => TypeName;

    // A date once read is a date worth keeping: a digest names content that cannot change underneath it, and a
    // stored version is never rewritten, so the instant one version of one image was built is asked of a
    // registry once for this process rather than once per scan of every version a watch's range keeps. A version
    // the registry gives no date for is remembered as such, which is what stops a registry that will never answer
    // from costing its whole version count of extra requests on every interval. Keyed on the repository and the
    // digest rather than on the tag, because a tag is a mutable name: two tags of the same content are dated
    // once, and a tag re-pushed with new content is not answered with the old date.
    private readonly ConcurrentDictionary<string, DateTimeOffset?> dated = new();

    public OciReleaseSource(IHttpClientFactory clientFactory)
        : base(clientFactory) {}

    public override async Task<IReadOnlyList<Release>> CheckAsync(
        ReleaseWatchConfiguration config,
        CancellationToken token)
    {
        var _http = HttpClientFactory.CreateClient(nameof(OciReleaseSource));

        var parameters = OciReleaseParameters.ReadFrom(config.Parameters);

        // A registry reads an image by its repository endpoint: that is where its tags are listed, where its
        // manifests are read, and the most specific address a version of it has.
        var repository = $"https://{parameters.Registry}/v2/{parameters.Image}";

        // The token ghcr.io and Docker Hub want before they will answer anything about an image is fetched once
        // for the scan, and carried on every request made after it - the manifests and the blobs included, since
        // the `pull` scope a tag list is answered with already covers reading that image's manifests and pulling
        // its config, so no further exchange is started for any of them.
        var (tags, bearer) = await TagsAsync(_http, repository, token);

        var linq = tags.AsQueryable();

        if (!string.IsNullOrWhiteSpace(parameters.Version)) {
            var semver = new SemanticVersioning.Range(parameters.Version);

            // A tag that is not a version - `latest`, `1-alpine` - is out of the range rather than an error:
            // every registry answers with tags of that kind, and one of them cannot be allowed to end the scan
            // of an image the watch tracks (see `TagRange`, which reads a tag the same way here and in
            // `GitHubReleaseSource`).
            linq = linq.Where(v => TagRange.Satisfies(semver, v, parameters.IncludePrerelease));
        }

        // The tag list answers with names alone, and never with when the image behind a name was built, so every
        // version the watch keeps is asked of the registry as a manifest, and the date that manifest - or one of
        // the things it is made of, or the config one of those is about - carries is the date the release is
        // published at. That is at least one extra request per version the range kept on a scan that runs on its
        // interval, and the tags the range threw away are never asked about; the reads deeper than the manifest
        // happen once per version rather than once per scan, which is what `dated` is there for.
        var askedAt = DateTimeOffset.UtcNow;

        var releases = new List<Release>();

        foreach (var tag in linq)
        {
            var publishedAt = await PublishedAtAsync(_http, repository, tag, bearer, token);

            releases.Add(new Release
            {
                Version = tag,
                // A registry that writes no created date anywhere a source can read one, or refuses the read,
                // leaves the version published at the moment this scan asked for it: what every oci release
                // carried before.
                PublishedAt = publishedAt ?? askedAt,
                Url = $"{repository}/manifests/{tag}",
            });
        }

        return releases;
    }

    // The tags of an image, and the token the registry was made to hand over to get them. ghcr.io will not list
    // the tags of an image anyone may pull until it is handed a token, and says so with a `401` whose
    // `WWW-Authenticate` header describes the exchange to make (see `OciRegistryChallenge`). Nobody configures
    // a registry token, so the source makes that exchange itself; Docker Hub answers the same way, and a
    // registry that answers the request outright is still asked exactly once, as it was before - and is answered
    // with no token to carry on the requests that follow.
    private async Task<(List<string> Tags, string? Bearer)> TagsAsync(
        HttpClient http,
        string repository,
        CancellationToken token)
    {
        var url = $"{repository}/tags/list";

        var response = await AskAsync(http, url, null, null, token);

        // The token is fetched for the scan only when the registry asked for one, and is then carried by every
        // request that follows - so a registry that answers the request outright stays asked exactly once.
        string? bearer = null;

        var challenge = OciRegistryChallenge.From(response);

        if (challenge != null)
        {
            bearer = await TokenAsync(http, challenge, token);

            response = await AskAsync(http, url, bearer, null, token);
        }

        if (!response.IsSuccessStatusCode)
        {
            // A source that cannot answer says so, which is what lets the scan log this watch and go on
            // with the others. A `401` still unanswered here means the image is not one the challenge could
            // hand a token for: a private image needs credentials somebody would have to configure.
            throw new HttpRequestException($"The registry answered {(int)response.StatusCode} {response.ReasonPhrase} for {url}");
        }

        var tags = await response.Content.ReadFromJsonAsync<OciTagsResponse>(token);

        return (tags?.Tags ?? [], bearer);
    }

    // The date a version was published at, forgiving of a registry that cannot say: the version is already known
    // from the tag list, so a read that fails here - a registry that refuses it, an answer that will not be
    // read, a date written as no date - costs a published date and nothing else (see `PublishedAtAsync`'s caller,
    // which falls back to the moment the scan asked). The tag list keeps the opposite rule because there an
    // unanswered watch means an empty list, and an empty list reads as "this image publishes nothing", which
    // for a watch an inventory scan made would remove it and the versions recorded for every image it failed
    // to see.
    private async Task<DateTimeOffset?> PublishedAtAsync(
        HttpClient http,
        string repository,
        string tag,
        string? bearer,
        CancellationToken token)
    {
        try
        {
            return await CreatedUnderAsync(http, repository, tag, bearer, token);
        }
        catch (OperationCanceledException)
        {
            // A scan asked to stop stops. Only a registry that cannot answer is forgiven.
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // The instant a version of this image was built, taken from as little of the registry as will give it. The
    // manifest the name asked with names may annotate a date; a great many do not - a version of a multi-platform
    // image is answered as an index of platforms, and an index that carries no date says nothing about when the
    // platforms under it were built - so the search goes one level down, to one of those platforms: its own
    // annotations are where the builders that do write a date write it, and its config blob is where every
    // builder that built it at all wrote one (see `OciImageConfig`).
    //
    // One level, and one platform of it, because this is a request of its own for every version every watch
    // asks about on every interval: the answer wanted here is a date accurate to the minute, not a survey of
    // what each platform was built at. Kept against the digest the registry answered with (see `dated`), which is
    // what makes the level below free on the scans that follow: the manifest of a tag is still asked for, since a
    // tag is a mutable name and the digest is what a remembered date is true of.
    private async Task<DateTimeOffset?> CreatedUnderAsync(
        HttpClient http,
        string repository,
        string reference,
        string? bearer,
        CancellationToken token)
    {
        var response = await AskAsync(http, $"{repository}/manifests/{reference}", bearer, OciManifest.AcceptHeader, token);

        if (!response.IsSuccessStatusCode)
        {
            // A registry that refuses this, or has nothing left under that name, gives up on the date and nothing
            // else. Not remembered: a refusal says nothing about the content, so it is not worth caching as a
            // version this image can never have a date for.
            return null;
        }

        // What this answer is about, named by the registry rather than by the reference asked with - the same
        // content two tags name, which is what a date has to be keyed on to be true of both. A registry that
        // sends no digest is named by the reference it was asked with, which for a manifest read by digest is
        // already the digest.
        var key = $"{repository}@{DigestOf(response) ?? reference}";

        if (dated.TryGetValue(key, out var remembered))
        {
            return remembered;
        }

        var manifest = await response.Content.ReadFromJsonAsync<OciManifest>(token);

        var created = manifest?.CreatedAt;

        if (created == null)
        {
            var platform = manifest?.Manifests?.FirstOrDefault();

            if (!string.IsNullOrEmpty(platform?.Digest))
            {
                created = await CreatedUnderAsync(http, repository, platform.Digest, bearer, token);
            }
            else
            {
                created = await ConfigCreatedAsync(http, repository, manifest?.Config?.Digest, bearer, token);
            }
        }

        // A version this registry gives no date for, as well as one it gives a date for: both are facts about
        // content that cannot change underneath its digest.
        dated[key] = created;

        return created;
    }

    // The config blob a manifest names, asked for by digest with the token this scan already holds. The single
    // place a build date is written that almost every builder writes, and the last place to look.
    //
    // Read as text rather than as JSON: a blob comes back with the media type it was pushed with, and a JSON
    // reader of an HTTP client refuses an answer whose content type does not name JSON - which is the answer a
    // registry gives a config blob. The content type of a blob is nobody's promise about what is inside it.
    private static async Task<DateTimeOffset?> ConfigCreatedAsync(
        HttpClient http,
        string repository,
        string? digest,
        string? bearer,
        CancellationToken token)
    {
        if (string.IsNullOrEmpty(digest))
        {
            return null;
        }

        var response = await AskAsync(http, $"{repository}/blobs/{digest}", bearer, null, token);

        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var written = await response.Content.ReadAsStringAsync(token);

        return ReadCreated(written);
    }

    // The `created` field of a config blob, read as this source reads every date (see `OciCreated`): nothing for
    // a blob that is not JSON, has no such field, or writes a date no build happened at. Deserialised by hand
    // rather than through the HTTP client because of the content type a blob comes in (see `ConfigCreatedAsync`).
    private static DateTimeOffset? ReadCreated(string written)
    {
        try
        {
            var config = JsonSerializer.Deserialize<OciImageConfig>(written);

            return OciCreated.Parse(config?.Created);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // One request about an image: asked with the token this scan already holds, and naming the media types a
    // manifest comes in when what is asked for is a manifest - a registry picks the manifest to hand out of
    // that header, and `*/*` picks none (see `OciManifest.AcceptHeader`). A tag list and a blob are content
    // negotiation about nothing - the first has no kind, the second is named by digest - so both are asked with
    // no such header, and the token for an image is fetched once per scan, by `TagsAsync`, and never again.
    private static async Task<HttpResponseMessage> AskAsync(
        HttpClient http,
        string url,
        string? bearer,
        string? accept,
        CancellationToken token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);

        if (!string.IsNullOrEmpty(bearer))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        if (!string.IsNullOrEmpty(accept))
        {
            request.Headers.Add("Accept", accept);
        }

        return await http.SendAsync(request, token);
    }

    // The digest a registry names the content it answered with, when it names one. Two tags of the same version
    // are dated once because of it, and a registry that does not send one costs nothing: asked by digest already,
    // the reference asked with is the digest.
    private static string? DigestOf(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Docker-Content-Digest", out var values))
        {
            return null;
        }

        return values.FirstOrDefault();
    }

    // The token the challenge asks for: its `realm`, with `service` and `scope` as the query the challenge
    // named them with. Asked anonymously on purpose - the scope a tag list answers with is `pull` on the image
    // the request was about, which is what a public image gives anyone - and the value read from either spelling
    // a registry uses (see `OciTokenResponse`).
    private static async Task<string> TokenAsync(
        HttpClient http,
        OciRegistryChallenge challenge,
        CancellationToken token)
    {
        var response = await http.GetAsync(challenge.TokenUrl, token);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"The token endpoint answered {(int)response.StatusCode} {response.ReasonPhrase} for {challenge.TokenUrl}");
        }

        var answer = await response.Content.ReadFromJsonAsync<OciTokenResponse>(token);

        var bearer = answer?.Token;

        if (string.IsNullOrEmpty(bearer))
        {
            bearer = answer?.AccessToken;
        }

        if (string.IsNullOrEmpty(bearer))
        {
            // A token endpoint that answers without a token has not handed over anything to ask with.
            throw new HttpRequestException($"The token endpoint at {challenge.TokenUrl} answered without a token");
        }

        return bearer;
    }
}
