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

        var url = $"https://{parameters.Registry}/v2/{parameters.Image}/tags/list";

        var response = await _http.GetFromJsonAsync<OciTagsResponse>(url, token);

        if (response == null)
        {
            return [];
        }

        var linq = response.Tags.AsQueryable();

        if (!string.IsNullOrWhiteSpace(parameters.Version)) {
            var semver = new SemanticVersioning.Range(parameters.Version);
            linq = linq.Where(v => semver.IsSatisfied(SemanticVersioning.Version.Parse(v, true), parameters.IncludePrerelease));
        }

        return linq
            .Select(tag => new Release
            {
                Version = tag,
                PublishedAt = DateTimeOffset.UtcNow,
                Url = $"https://{parameters.Registry}/v2/{parameters.Image}/manifests/{tag}"
            }).ToList();
    }
}