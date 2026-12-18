using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace ReleaseRadar.Core.Sources.Releases;

public class OciReleaseSource : HttpReleaseSource
{
    // The type name a watch uses to pick this source. Its parameters are declared in OciReleaseParameters,
    // which is marked with this name: a scan reads the keys through that class, and so does the form, and
    // the watches an inventory scan creates for the images it observes (see OciReleaseWatches).
    public const string TypeName = "oci";

    public override string Type => TypeName;

    public OciReleaseSource(IHttpClientFactory clientFactory)
        : base(clientFactory) {}

    public override async Task<IReadOnlyList<Release>> CheckAsync(
        ReleaseWatchConfiguration config,
        CancellationToken token)
    {
        var _http = HttpClientFactory.CreateClient(nameof(OciReleaseSource));

        var parameters = OciReleaseParameters.ReadFrom(config.Parameters);

        // A registry reads an image by its repository endpoint: that is where its tags are listed, and the
        // most specific address a version of it has.
        var repository = $"https://{parameters.Registry}/v2/{parameters.Image}";

        var tags = (await TagsAsync(_http, repository, token)).Tags;

        var linq = tags.AsQueryable();

        if (!string.IsNullOrWhiteSpace(parameters.Version)) {
            var semver = new SemanticVersioning.Range(parameters.Version);

            // A tag that is not a version - `latest`, `1-alpine` - is out of the range rather than an error:
            // every registry answers with tags of that kind, and one of them cannot be allowed to end the scan
            // of an image the watch tracks (see `TagRange`, which reads a tag the same way here and in
            // `GitHubReleaseSource`).
            linq = linq.Where(v => TagRange.Satisfies(semver, v, parameters.IncludePrerelease));
        }

        return linq
            .Select(tag => new Release
            {
                Version = tag,
                PublishedAt = DateTimeOffset.UtcNow,
                Url = $"{repository}/manifests/{tag}",
            }).ToList();
    }

    // The tags of an image, asked for the way its registry wants them asked for. ghcr.io will not list the
    // tags of an image anyone may pull until it is handed a token, and says so with a `401` whose
    // `WWW-Authenticate` header describes the exchange to make (see `OciRegistryChallenge`). Nobody configures
    // a registry token, so the source makes that exchange itself; Docker Hub answers the same way, and a
    // registry that answers the request outright is still asked exactly once, as it was before.
    private async Task<OciTagsResponse> TagsAsync(
        HttpClient http,
        string repository,
        CancellationToken token)
    {
        var url = $"{repository}/tags/list";

        var response = await http.GetAsync(url, token);

        var challenge = OciRegistryChallenge.From(response);

        if (challenge != null)
        {
            var bearer = await TokenAsync(http, challenge, token);

            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

            response = await http.SendAsync(request, token);
        }

        if (!response.IsSuccessStatusCode)
        {
            // A source that cannot answer says so, which is what lets the scan log this watch and go on
            // with the others. A `401` still unanswered here means the image is not one the challenge could
            // hand a token for: a private image needs credentials somebody would have to configure.
            throw new HttpRequestException($"The registry answered {(int)response.StatusCode} {response.ReasonPhrase} for {url}");
        }

        return await response.Content.ReadFromJsonAsync<OciTagsResponse>(token) ?? new OciTagsResponse();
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
