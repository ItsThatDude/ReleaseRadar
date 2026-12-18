using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ReleaseRadar.Core.Sources.Releases;

public class OciReleaseSource : HttpReleaseSource, IVersionDater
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

    // The token one tag exchange fetched, kept for as long as the process lives: the `pull` scope a tag list
    // is answered with already covers reading that image's manifests and pulling its config, so a pass that
    // asks about dates without reading a tag list - the queue of `VersionDatingQueue`, worked through after
    // the scan by `ReleaseScanService` - travels with that same token rather than starting the exchange again.
    private readonly ConcurrentDictionary<string, string?> bearers = new();

    // A registry answers `429` to the process rather than to one watch, so the moment it says asking again is
    // welcome is kept once here for every watch to ask about; `backoff` is the wait guessed for an answer that
    // says no more than "full", doubled for each one given, so a rate-limited registry is asked about dates
    // less and less often until it stops saying it is full. Both are read and written under `quota`, since
    // scans are serialised and the queue is worked through beside them.
    private readonly object quota = new();
    private DateTimeOffset opensAt = DateTimeOffset.MinValue;
    private TimeSpan backoff = TimeSpan.FromSeconds(1);

    // Attempts one request gets after the first when a registry blames its own server rather than the watch -
    // a `5xx`, or the connection dropping - waited out with a delay that doubles each time. Short on purpose:
    // anything longer belongs to the queue, which carries it across scans more cheaply than holding a scan
    // open does, and a `429` never comes here at all (see `AskAsync`).
    private const int retries = 2;
    private static readonly TimeSpan retry = TimeSpan.FromMilliseconds(250);

    // The longest wait this source will guess for itself. A registry that spells out a longer one is believed
    // (see `NoteQuota`); this ceiling belongs to the ones that only say they are full, and stops a watch from
    // going quiet about its dates for longer than a minute at a time without being told a wait.
    private static readonly TimeSpan ceiling = TimeSpan.FromMinutes(1);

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
        // published at. The tags the range threw away are never asked about.
        //
        // That is a request per version the range kept on a scan that runs on its interval, which is what carries
        // a watch over many versions into a registry's rate limit, so two things bound it. A watch that says
        // `dateVersions` is off asks nothing below the tag list at all: it is there to say what is new, and
        // a version it reports is published at the moment the scan saw it. And a watch that does ask for its
        // dates is answered `VersionDatingQueue.BatchSize` of them per scan - the rest are queued by
        // `ReleaseScanService` and dated after the scan has reported every version, which is what keeps a
        // hundred-version watch's first scan short instead of paying a hundred requests before it says
        // anything (see `DateVersionsAsync`).
        var askedAt = DateTimeOffset.UtcNow;
        var dating = parameters.DateVersions ? VersionDatingQueue.BatchSize : 0;

        var releases = new List<Release>();

        foreach (var tag in linq)
        {
            var dated = Unanswered;

            if (dating > 0 && await QuotaOpenAsync(token))
            {
                dating--;
                dated = await PublishedAtAsync(_http, repository, tag, bearer, token);
            }

            releases.Add(new Release
            {
                Version = tag,
                // A registry that writes no created date anywhere a source can read one, or refuses the read,
                // leaves the version published at the moment this scan asked for it: what every oci release
                // carried before. A version this scan did not ask about is published at that moment too, and the
                // queue the scan service works through afterwards is what replaces it with the date, which is
                // how the versions beyond this scan's batch get their dates without holding that scan open.
                PublishedAt = dated.Created ?? askedAt,
                Url = $"{repository}/manifests/{tag}",
            });
        }

        return releases;
    }

    // Whether the versions of this watch are worth the requests a published date costs, and so whether the
    // queue has anything to work through for it. A watch that carries no `dateVersions` key at all - one made
    // before this setting existed - dates its versions as it always did; a watch that says the key is `false`
    // asks its registry once, for the tag list, and nothing else.
    public bool DatesVersions(ReleaseWatchConfiguration watch)
    {
        return OciReleaseParameters.ReadFrom(watch.Parameters).DateVersions;
    }

    // The published dates of versions a watch has already reported: the queue worked through, after the scan
    // that reported them has finished. A pass asks until the versions it was given are done or the registry
    // says it is full, and answers for every version it looked at - one the registry says was built at no
    // recorded instant is answered with no date, which settles it rather than leaving it to be asked about
    // again on the next pass. A version the pass never reached, or whose read the registry refused, is absent,
    // and the scan service puts it back in the queue (see `VersionDatingQueue`).
    public async Task<Dictionary<string, DateTimeOffset?>> DateVersionsAsync(
        ReleaseWatchConfiguration watch,
        IReadOnlyList<string> versions,
        CancellationToken token)
    {
        var client = HttpClientFactory.CreateClient(nameof(OciReleaseSource));

        var parameters = OciReleaseParameters.ReadFrom(watch.Parameters);
        var repository = $"https://{parameters.Registry}/v2/{parameters.Image}";

        // The manifest requests need the token the registry wants for that image, and the tag list is the
        // cheapest request carrying its challenge: a pass that never read one probes for the challenge and
        // throws the answer away. A watch whose tag list was read on this process already has that token kept,
        // which makes this free.
        var bearer = await BearerAsync(client, repository, token);

        var answered = new Dictionary<string, DateTimeOffset?>();

        foreach (var version in versions)
        {
            token.ThrowIfCancellationRequested();

            // A wait the pass can afford it takes there and then; one it cannot ends the pass, and what has
            // not been reached stays waiting for the next one rather than pushing a registry that just said
            // it was full.
            if (!await QuotaOpenAsync(token))
            {
                break;
            }

            var answer = await PublishedAtAsync(client, repository, version, bearer, token);
            if (!answer.Answered)
            {
                continue;
            }

            answered[version] = answer.Created;
        }

        return answered;
    }

    // Whether the registry will take a request now. A wait it named that one pass can sit out is sat out here,
    // which is what lets a `Retry-After: 3` cost a pass three seconds rather than a whole scan; one it cannot
    // afford is answered with `false`, which ends that pass and leaves the versions it has not reached waiting
    // for the next. Nothing is asked while the wait is open, which is the difference between a watch paying a
    // registry's rate limit down and one being refused by it.
    private async Task<bool> QuotaOpenAsync(CancellationToken token)
    {
        TimeSpan wait;
        lock (quota)
        {
            wait = opensAt - DateTimeOffset.UtcNow;
        }

        if (wait <= TimeSpan.Zero)
        {
            return true;
        }

        if (wait > OciRetryAfter.Patient)
        {
            return false;
        }

        await Task.Delay(wait, token);
        return true;
    }

    // What a registry said about its own budget, kept for the process to ask about rather than relearn from a
    // refusal. Three answers are read together, since registries spell the same fact in different headers:
    // `Retry-After` names a wait, `X-RateLimit-Reset` names the instant the window refills, and the largest of
    // what they name is the moment to ask again. `X-RateLimit-Remaining` reaching the end of the window - and
    // `X-RateLimit-Limit` saying how short that end is - is read off every answer, not only a `429`, so a pass
    // that can see it is about to run out stops before the registry has to refuse it. An answer that names
    // nothing at all is the case this source guesses for itself, with `backoff` doubling each time, which is
    // what keeps a registry that only says "full" from being asked about dates at every scan for as long as its
    // budget is spent.
    private void NoteQuota(HttpResponseMessage response, DateTimeOffset askedAt)
    {
        var retry = OciRetryAfter.From(response, askedAt);
        var reset = OciRateLimit.ResetsAt(response, askedAt);

        var wait = TimeSpan.Zero;
        if (retry is not null)
        {
            wait = retry.Value;
        }

        if (reset is not null)
        {
            wait = max(wait, reset.Value - DateTimeOffset.UtcNow);
        }

        var spent = OciRateLimit.Spent(response);
        if (wait <= TimeSpan.Zero)
        {
            wait = backoff;
        }

        lock (quota)
        {
            opensAt = max(opensAt, DateTimeOffset.UtcNow + wait);

            if (spent || response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                backoff = min(backoff + backoff, ceiling);
            }
        }
    }

    private static DateTimeOffset max(DateTimeOffset first, DateTimeOffset second)
    {
        return first > second ? first : second;
    }

    private static TimeSpan max(TimeSpan first, TimeSpan second)
    {
        return first > second ? first : second;
    }

    private static TimeSpan min(TimeSpan first, TimeSpan second)
    {
        return first < second ? first : second;
    }

    // The one request that answers whether this process already holds the token that image's manifests are
    // asked for with: the tag list, the cheapest request carrying that image's challenge. A watch whose tag list
    // a scan read on this process already has its token kept, which makes this free; one the queue reaches
    // without one follows the challenge it is answered with and throws away the tags, since only the token is
    // being asked for.
    private async Task<string?> BearerAsync(HttpClient http, string repository, CancellationToken token)
    {
        if (bearers.TryGetValue(repository, out var kept))
        {
            return kept;
        }

        var response = await AskAsync(http, $"{repository}/tags/list", null, null, token);
        try
        {
            var challenge = response.StatusCode == HttpStatusCode.Unauthorized
                ? OciRegistryChallenge.From(response)
                : null;
            if (challenge is null)
            {
                // The registry lists this image's tags without being asked for a token, so its manifests need
                // none either - and this is the answer to keep, since one probe per image per process is all a
                // queue needs to learn it.
                bearers[repository] = null;
                return null;
            }

            var bearer = await TokenAsync(http, challenge, token);
            bearers[repository] = bearer;
            return bearer;
        }
        finally
        {
            response.Dispose();
        }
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

            // Kept for the process rather than this scan: a pass that asks about dates without reading the tag
            // list travels with this token rather than starting the exchange again (see `BearerAsync`).
            bearers[repository] = bearer;

            response = await AskAsync(http, url, bearer, null, token);
        }
        else
        {
            // The scan read this image's tags without a token, which is what the queue of its versions asks
            // about without one: remembered, so a dating pass does not re-ask a registry that was already
            // answered.
            bearers[repository] = null;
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

    // Whether a version's date was answered, and what it was answered with: a registry that writes no created
    // date anywhere a source can read one has answered, and its version is settled at having no date rather
    // than left to be asked about on every pass. One that refused the read, or answered something that will not
    // be read, has answered nothing about the content, and the version goes back to the queue for a later pass
    // (see `VersionDatingQueue`).
    private sealed record DateAnswer(bool Answered, DateTimeOffset? Created);

    // The date a version was published at, forgiving of a registry that cannot say: the version is already known
    // from the tag list, so a read that fails here - a registry that refuses it, an answer that will not be
    // read, a date written as no date - costs a published date and nothing else. What it is not forgiving of is
    // a cancellation: a scan or a pass asked to stop stops.
    private async Task<DateAnswer> PublishedAtAsync(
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
            throw;
        }
        catch (Exception)
        {
            return Unanswered;
        }
    }

    private static readonly DateAnswer Unanswered = new(Answered: false, Created: null);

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
    private async Task<DateAnswer> CreatedUnderAsync(
        HttpClient http,
        string repository,
        string reference,
        string? bearer,
        CancellationToken token)
    {
        var response = await AskAsync(http, $"{repository}/manifests/{reference}", bearer, OciManifest.AcceptHeader, token);

        if (!response.IsSuccessStatusCode)
        {
            // A registry that refuses this, or has nothing left under that name, has answered nothing about the
            // content: nothing is remembered, and the version is left waiting for a later pass rather than
            // settled at a date it can never have. That is the difference this keeps between a version a builder
            // wrote no date for, which is settled, and one whose read the registry refused (see `DateAnswer`).
            return Unanswered;
        }

        // What this answer is about, named by the registry rather than by the reference asked with - the same
        // content two tags name, which is what a date has to be keyed on to be true of both. A registry that
        // sends no digest is named by the reference it was asked with, which for a manifest read by digest is
        // already the digest.
        var key = $"{repository}@{DigestOf(response) ?? reference}";

        if (dated.TryGetValue(key, out var remembered))
        {
            return new DateAnswer(Answered: true, Created: remembered);
        }

        var manifest = await response.Content.ReadFromJsonAsync<OciManifest>(token);

        var created = manifest?.CreatedAt;

        if (created == null)
        {
            var platform = manifest?.Manifests?.FirstOrDefault();

            // One level down, into one of the platforms this index names by digest, and the config blob that
            // platform is about, under the same rules as this read: a refusal down there leaves this version
            // unanswered, and a date down there answers it - remembered against the digest that date came with,
            // which is what makes the level below free the next time this content is asked about, as the queue
            // does when a pass stopped partway through a version.
            var below = !string.IsNullOrEmpty(platform?.Digest)
                ? await CreatedUnderAsync(http, repository, platform.Digest, bearer, token)
                : await ConfigCreatedAsync(http, repository, manifest?.Config?.Digest, bearer, token);

            if (!below.Answered)
            {
                return Unanswered;
            }

            created = below.Created;
        }

        // A version this registry gives no date for, as well as one it gives a date for: both are facts about
        // content that cannot change underneath its digest.
        dated[key] = created;

        return new DateAnswer(Answered: true, Created: created);
    }

    // The config blob a manifest names, asked for by digest with the token this scan already holds. The single
    // place a build date is written that almost every builder writes, and the last place to look.
    //
    // Read as text rather than as JSON: a blob comes back with the media type it was pushed with, and a JSON
    // reader of an HTTP client refuses an answer whose content type does not name JSON - which is the answer a
    // registry gives a config blob. The content type of a blob is nobody's promise about what is inside it.
    private async Task<DateAnswer> ConfigCreatedAsync(
        HttpClient http,
        string repository,
        string? digest,
        string? bearer,
        CancellationToken token)
    {
        if (string.IsNullOrEmpty(digest))
        {
            // The manifest names no config blob to ask about, which is an answer rather than a read that failed:
            // there was nothing further down to look in.
            return new DateAnswer(Answered: true, Created: null);
        }

        var response = await AskAsync(http, $"{repository}/blobs/{digest}", bearer, null, token);

        if (!response.IsSuccessStatusCode)
        {
            return Unanswered;
        }

        var written = await response.Content.ReadAsStringAsync(token);

        return new DateAnswer(Answered: true, Created: ReadCreated(written));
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
    // One request, and the retries a registry's own server gets: an answer that blames the server rather than
    // the watch - a `5xx`, or the connection dropping - is asked for once more after a delay that doubles each
    // attempt, `retries` of them. A manifest that answers `500` once is a hitch, and the version it was asked
    // about would only be asked about again by the queue anyway.
    //
    // A `429` is never retried here, whatever its `Retry-After` says, which is the difference between the two
    // answers: the registry has said it is full, and pushing on while it is spends a budget shared by every
    // watch in this process. What that answer names is read here - the wait, the instant its window refills,
    // the budget it says is left - and kept once for every watch to ask about, since a rate limit belongs to
    // the registry rather than to the watch that tripped it (see `NoteQuota`, `QuotaOpenAsync`). The status
    // itself travels back to the caller, which is where an unanswered tag list is still the failure it was.
    private async Task<HttpResponseMessage> AskAsync(
        HttpClient http,
        string url,
        string? bearer,
        string? accept,
        CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(Ask(url, bearer, accept), token);
            }
            catch (OperationCanceledException)
            {
                // A scan asked to stop stops, mid-retry as anywhere else.
                throw;
            }
            catch (HttpRequestException) when (attempt < retries)
            {
                await Task.Delay(retry * (1 << attempt), token);
                continue;
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                NoteQuota(response, DateTimeOffset.UtcNow);
                return response;
            }

            // A registry that is not refusing this request may still have said its window is at its end, and
            // that is worth reading before the refusal arrives: a pass that sees it stops asking there rather
            // than paying for a `429` to learn it.
            if (OciRateLimit.Spent(response))
            {
                NoteQuota(response, DateTimeOffset.UtcNow);
            }

            if (response.IsSuccessStatusCode || attempt >= retries || (int) response.StatusCode < 500)
            {
                return response;
            }

            response.Dispose();
            await Task.Delay(retry * (1 << attempt), token);
        }

        throw new UnreachableException();
    }

    private static HttpRequestMessage Ask(string url, string? bearer, string? accept)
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

        return request;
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
