using System.Text.Json.Serialization;

namespace ReleaseRadar.Core.Sources.Releases;

/// What a registry's token endpoint answers with: the token a challenge asked for, spelled `token` by ghcr.io
/// and Docker Hub and `access_token` by registries that follow the same exchange more literally. The rest of
/// the answer is nobody's to read here: ghcr.io leaves an expiry out altogether, which costs nothing because
/// a token is fetched for the scan that needs it rather than kept across scans (see `OciReleaseSource`).
public class OciTokenResponse
{
    [JsonPropertyName("token")]
    public string? Token { get; set; }

    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }
}
