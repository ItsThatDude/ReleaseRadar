using System.Text.Json.Serialization;

namespace ReleaseRadar.Core.Sources.Releases;

/// Something a manifest names by digest rather than by a tag: one platform's manifest inside the index a tag
/// names, or the config blob a single platform's manifest is about. Both are asked about by that digest - a
/// manifest at `/v2/<image>/manifests/<digest>`, a blob at `/v2/<image>/blobs/<digest>` - and a digest names
/// content that cannot change underneath it, which is what makes a date read of it worth keeping for as long as
/// this process lives rather than re-asking a registry for it on every scan (see `OciReleaseSource`).
public class OciDigest
{
    [JsonPropertyName("digest")]
    public string Digest { get; set; } = string.Empty;
}
