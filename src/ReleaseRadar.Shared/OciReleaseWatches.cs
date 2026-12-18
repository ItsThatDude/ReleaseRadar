using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Parameters;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared;

/// An inventory watch can ask for the images it observes to be watched for new versions as well: every
/// image it sees becomes an ordinary `oci` release watch, so the release feed covers what the cluster
/// runs instead of only saying that some version of it is running. The inventory watch asks with its
/// `createReleaseWatches` parameter, and the watches it gets are edited and deleted like any other.
public static class OciReleaseWatches
{
    // The parameter an inventory watch sets to "true" to ask for release watches. That is the key
    // KubernetesInventoryParameters declares for the flag, so the form offering the tick box and this
    // read cannot drift apart. Flags in this codebase are the text "true", which is how includePrerelease
    // is read too.
    public const string CreateParameter = KubernetesInventoryParameters.CreateReleaseWatchesKey;

    /// Whether this inventory watch asks for release watches of the images it observes.
    public static bool CreatesRequested(InventoryWatchConfiguration watch)
    {
        return ParameterText.IsEnabled(watch.Parameters.GetValueOrDefault(CreateParameter));
    }

    /// The images an inventory watch observed that no release watch covers yet, as configurations
    /// ready to save. An image another watch already tracks - one made by hand, or by an earlier scan
    /// of this same watch - is left out, so repeated scans cannot pile up watches for one image.
    public static List<ReleaseWatchConfiguration> NotYetWatched(
        InventoryWatchConfiguration watch,
        IReadOnlyList<InventoryVersion> observed,
        IReadOnlyList<ReleaseWatchConfiguration> existingWatches)
    {
        if (!CreatesRequested(watch))
        {
            return [];
        }

        // Registry and image name together are what "this image is already watched" means: two
        // spellings of the same image are one watch, and a different registry is not.
        var watched = existingWatches
            .Where(existing => existing.Type == OciReleaseSource.TypeName)
            .Select(TrackedImageOf)
            .OfType<TrackedImage>()
            .ToHashSet();

        var missing = new List<ReleaseWatchConfiguration>();

        foreach (var entry in observed)
        {
            var image = ImageOf(entry.Name);

            if (image == null || watched.Contains(image))
            {
                continue;
            }

            watched.Add(image);
            missing.Add(CreateFor(watch, entry.Name, image));
        }

        return missing;
    }

    private static TrackedImage? TrackedImageOf(ReleaseWatchConfiguration watch)
    {
        // Read the way an oci source reads it, so "what this watch tracks" cannot be spelled differently
        // from what the watch itself asks for.
        var parameters = OciReleaseParameters.ReadFrom(watch.Parameters);

        return string.IsNullOrEmpty(parameters.Registry) || string.IsNullOrEmpty(parameters.Image)
            ? null
            : new TrackedImage(parameters.Registry, parameters.Image);
    }

    private static ReleaseWatchConfiguration CreateFor(
        InventoryWatchConfiguration watch,
        string reference,
        TrackedImage image)
    {
        return new ReleaseWatchConfiguration
        {
            // No id: the repository gives a created watch one, which is what the caller then addresses
            // it by (see the CreateAsync overrides in both repositories).
            Name = reference,
            Type = OciReleaseSource.TypeName,
            Parameters = new Dictionary<string, string>
            {
                [OciReleaseParameters.RegistryKey] = image.Registry,
                [OciReleaseParameters.ImageKey] = image.Repository,
                // No range. A range makes the source read every tag as a version, and the tags a
                // registry answers with include ones that are not ("latest"), so the watch is left
                // to report all of them and narrowed from the UI afterwards if that is too many.
                [OciReleaseParameters.VersionKey] = string.Empty,
                // The inventory watch's own answer about pre-releases carries over to what it creates.
                [OciReleaseParameters.IncludePrereleaseKey] = IncludePrereleaseOf(watch),
            },
        };
    }

    private static string IncludePrereleaseOf(InventoryWatchConfiguration watch)
    {
        // Read the way an inventory source reads it, and answered with the text a flag is stored as, which
        // is what a tick box in the form would answer with too.
        return ParameterText.Of(KubernetesInventoryParameters.ReadFrom(watch.Parameters).IncludePrerelease);
    }

    // The registry and the repository path a reference names, which is what an oci watch asks for.
    private record TrackedImage(string Registry, string Repository);

    // Docker's own rule for the first part of a reference: it names a registry when it has a "."
    // or a ":" in it, or is "localhost"; anything else is an image on Docker Hub, where the
    // official images live under "library/" ("nginx", "library/nginx" and "org/app" are all Hub).
    private static TrackedImage? ImageOf(string reference)
    {
        var trimmed = reference.Trim();
        var slash = trimmed.IndexOf('/');
        var first = slash < 0 ? trimmed : trimmed[..slash];

        if (slash > 0 && (first == "localhost" || first.Contains('.') || first.Contains(':')))
        {
            var repository = trimmed[(slash + 1)..];

            return string.IsNullOrEmpty(repository) || repository.Contains(':')
                ? null
                : new TrackedImage(first, repository);
        }

        // A digest or a leftover tag ("sha256:...") is not something a registry can be asked about.
        if (trimmed.Contains(':') || string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return new TrackedImage(
            "registry-1.docker.io",
            trimmed.Contains('/') ? trimmed : $"library/{trimmed}");
    }
}
