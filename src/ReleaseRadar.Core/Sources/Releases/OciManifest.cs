namespace ReleaseRadar.Core.Sources.Releases;

/// What a registry answers `GET /v2/<image>/manifests/<tag>` with, as far as this source reads it. Both the
/// image manifest a single platform has and the index of platforms a tag names on a multi-platform image carry
/// `annotations`, and `org.opencontainers.image.created` among them is when the image was built - the only date
/// a registry will say a version was published at, since the tag list that named it answers with names alone.
/// The spec leaves the annotations, and that entry inside them, optional, and in practice they are rarer than
/// optional suggests: writing them is what the builder chose to do rather than anything a registry adds, and
/// ghcr.io and Docker Hub both hand over manifests carrying no annotations at all. A manifest that answers
/// without a date is therefore an answer here and not a failure - and not the end of the search either, since
/// what an index is made of, and what a manifest is about, are named below (see `OciReleaseSource`).
public class OciManifest
{
    /// The annotation the OCI spec defines for the instant an image was built.
    public const string CreatedAnnotation = "org.opencontainers.image.created";

    /// The media types a manifest comes in, which is what a manifest request asks with. Naming them is not
    /// ceremony: a registry answers a manifest request it cannot pick a type out of with no manifest at all,
    /// and `*/*` picks none. Index types come first, so a multi-platform image is answered as the index its
    /// tag names rather than as one of the platforms under it.
    public const string AcceptHeader =
        "application/vnd.oci.image.index.v1+json, " +
        "application/vnd.oci.image.manifest.v1+json, " +
        "application/vnd.docker.distribution.manifest.list.v2+json, " +
        "application/vnd.docker.distribution.manifest.v2+json";

    public string MediaType { get; set; } = string.Empty;

    public Dictionary<string, string>? Annotations { get; set; }

    /// The platforms an index is made of, when the answer is an index, and the config a single platform's
    /// manifest is about, when it is one. Both are named by digest (see `OciDigest`) and either is where a date
    /// this answer lacks may be found one level down.
    public List<OciDigest>? Manifests { get; set; }

    public OciDigest? Config { get; set; }

    /// The date the image was built, as this manifest annotates it - nothing when it annotates no such thing,
    /// which is the common answer rather than the exceptional one. Read out of <see cref="Annotations"/> rather
    /// than carried as a field of its own, so the annotation's spelling lives in one place and a manifest
    /// cannot answer with a date that is not the one it annotated.
    public DateTimeOffset? CreatedAt => OciCreated.Parse(Annotations?.GetValueOrDefault(CreatedAnnotation));
}
