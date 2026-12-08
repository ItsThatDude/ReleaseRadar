using System.Net.Http.Json;

namespace ReleaseRadar.Core.Sources;

public class OciWatchSource : HttpWatchSource
{
    public override string Type => "oci";

    public OciWatchSource(IHttpClientFactory clientFactory)
        : base(clientFactory) {}

    public override async Task<IReadOnlyList<ReleaseEvent>> CheckAsync(
        WatchConfiguration config,
        CancellationToken token)
    {
        var _http = HttpClientFactory.CreateClient(nameof(OciWatchSource));

        var registry = config.Parameters.GetValueOrDefault("registry", "");
        var image = config.Parameters.GetValueOrDefault("image", "");
        var includePrerelease = config.Parameters.GetValueOrDefault("includePrerelease", "");
        var version = config.Parameters.GetValueOrDefault("version", "");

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
            .Select(tag => new ReleaseEvent
            {
                Version = tag,
                PublishedAt = DateTimeOffset.UtcNow,
                Url = $"https://{registry}/v2/{image}/manifests/{tag}"
            }).ToList();
    }
}