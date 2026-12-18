using System.Net;
using System.Text.RegularExpressions;

namespace ReleaseRadar.Core.Sources.Releases;

/// A registry that will not list an image until it is given a token says so with a `401` and a
/// `WWW-Authenticate: Bearer realm="...",service="...",scope="..."` challenge, which is what ghcr.io does
/// for an image anyone may pull - and what Docker Hub does too. The challenge is the whole exchange: `realm`
/// is where to ask for a token, and `service` and `scope` say who that token is for and what it may be used
/// for. Reading it instead of hard-coding one registry's token endpoint is what lets one source watch ghcr,
/// Docker Hub and anything else that follows the scheme, and the `scope` a tag list answers with is already
/// the right one to ask for: the registry named the image the request was about.
public sealed class OciRegistryChallenge
{
    /// The request for the token this challenge asks for: `realm`, carrying `service` and `scope` as its
    /// query. Both are escaped, so a scope like `repository:org/image:pull` survives the trip.
    public Uri TokenUrl { get; }

    private OciRegistryChallenge(Uri realm, string? service, string? scope)
    {
        var query = new List<string>();

        if (!string.IsNullOrEmpty(service))
        {
            query.Add($"service={Uri.EscapeDataString(service)}");
        }

        if (!string.IsNullOrEmpty(scope))
        {
            query.Add($"scope={Uri.EscapeDataString(scope)}");
        }

        // A realm that carries a query of its own already asked for something, so the challenge's own fields
        // go next to that rather than replacing it.
        var separator = string.IsNullOrEmpty(realm.Query) ? "?" : "&";

        TokenUrl = query.Count == 0 ? realm : new Uri($"{realm}{separator}{string.Join("&", query)}");
    }

    // realm, service and scope, as the challenge spells them: quoted fields, in any order, and other fields
    // a registry adds - an `error`, for one - are simply not read.
    private static readonly Regex Field = new("(\\w+)\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);

    /// The challenge a response carries, when it carries one this source can answer.
    public static OciRegistryChallenge? From(HttpResponseMessage response)
    {
        // Only a `401` comes with a challenge, and only a Bearer challenge describes a token that can be
        // fetched with a request: `Basic`, or no header at all, is a registry asking for something a person
        // would have to configure, so it stays no challenge here rather than a guessed-at one.
        if (response.StatusCode != HttpStatusCode.Unauthorized
            || !response.Headers.TryGetValues("WWW-Authenticate", out var headers))
        {
            return null;
        }

        var challenge = headers.FirstOrDefault();

        if (challenge == null || !challenge.Trim().StartsWith("Bearer", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var fields = new Dictionary<string, string>();

        foreach (Match match in Field.Matches(challenge))
        {
            fields.TryAdd(match.Groups[1].Value.ToLowerInvariant(), match.Groups[2].Value);
        }

        var realm = fields.GetValueOrDefault("realm");

        // A challenge that names no realm, or names one that is not a URL at all, is as much a dead end as no
        // header at all: the exchange stays with the realm the registry gave, never a guessed one.
        Uri? location = null;

        if (!Uri.TryCreate(realm, UriKind.Absolute, out location) || location == null)
        {
            return null;
        }

        return new OciRegistryChallenge(location, fields.GetValueOrDefault("service"), fields.GetValueOrDefault("scope"));
    }
}
