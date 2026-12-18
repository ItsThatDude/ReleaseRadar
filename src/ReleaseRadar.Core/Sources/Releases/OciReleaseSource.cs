using System.Net.Http.Json;

namespace ReleaseRadar.Core.Sources.Releases;

public class OciReleaseSource : HttpReleaseSource
{
    // The type name a watch uses to pick this source, and the parameters it reads. A scan also
    // builds these watches (see OciReleaseWatches), so the names are stated once, here.
    public const string TypeName = "oci";
    public const string RegistryParameter = "registry";
    public const string ImageParameter = "image";
    public const string VersionParameter = "version";
    public const string IncludePrereleaseParameter = "includePrerelease";

    public override string Type => TypeName;

    public OciReleaseSource(IHttpClientFactory clientFactory)
        : base(clientFactory) {}

    public override async Task<IReadOnlyList<Release>> CheckAsync(
        ReleaseWatchConfiguration config,
        CancellationToken token)
    {
        var _http = HttpClientFactory.CreateClient(nameof(OciReleaseSource));

        var registry = config.Parameters.GetValueOrDefault(RegistryParameter, "");
        var image = config.Parameters.GetValueOrDefault(ImageParameter, "");
        var includePrerelease = config.Parameters.GetValueOrDefault(IncludePrereleaseParameter, "");
        var version = config.Parameters.GetValueOrDefault(VersionParameter, "");

        var url = $"https://{registry}/v2/{image}/tags/list";

        var response = await _http.GetFromJsonAsync<OciTagsResponse>(url, token);

        if (response == null)
        {
            return [];
        }

        var linq = response.Tags.AsQueryable();

        if (!string.IsNullOrWhiteSpace(version)) {
            var semver = new SemanticVersioning.Range(version);
            linq = linq.Where(v => semver.IsSatisfied(SemanticVersioning.Version.Parse(v, true), includePrerelease == "true"));
        }

        return linq
            .Select(tag => new Release
            {
                Version = tag,
                PublishedAt = DateTimeOffset.UtcNow,
                Url = $"https://{registry}/v2/{image}/manifests/{tag}"
            }).ToList();
    }
}