using System.Text.Json.Serialization;

namespace ReleaseRadar.Core.Sources.Releases;

/// What a registry answers `GET /v2/<image>/blobs/<digest>` with, for the config blob an image manifest names -
/// as far as this source reads it, one field. This is where a build date is found when the manifests above it
/// carry none: a registry answers a version of a multi-platform image with an index of platforms that says nothing
/// about when anything was built, and most registries write no created annotation at all since writing one is the
/// builder's choice rather than the registry's, but the config of a platform says when that platform was built -
/// within a minute or two of when the version was pushed, which is close enough to be the date the release is
/// published at. Read as text rather than as JSON by whoever asks for it: a blob comes back with the media type
/// it was pushed with, and that is not a promise a JSON reader would accept (see `OciReleaseSource`).
public class OciImageConfig
{
    [JsonPropertyName("created")]
    public string? Created { get; set; }
}
