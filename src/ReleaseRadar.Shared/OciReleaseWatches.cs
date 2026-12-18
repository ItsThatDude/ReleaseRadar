using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Parameters;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared;

/// An inventory watch can ask for the images it observes to be watched for new versions as well: every
/// image it sees becomes an ordinary `oci` release watch, so the release feed covers what the cluster
/// runs instead of only saying that some version of it is running. The inventory watch asks with its
/// `createReleaseWatches` parameter, and the watches it gets remember which inventory watch made them,
/// which is what lets a later scan drop the watch of an image the cluster no longer runs. A watch someone
/// made by hand is never touched by that: it carries no link.
public static class OciReleaseWatches
{
    // The parameter an inventory watch sets to "true" to ask for release watches. That is the key
    // KubernetesInventoryParameters declares for the flag, so the form offering the tick box and this
    // read cannot drift apart. Flags in this codebase are the text "true", which is how includePrerelease
    // is read too.
    public const string CreateParameter = KubernetesInventoryParameters.CreateReleaseWatchesKey;

    // The parameter an inventory watch sets to "true" to keep the release watches it made for images it
    // no longer observes. Left off - like any flag a watch never set - the watch goes with the image.
    public const string KeepParameter = KubernetesInventoryParameters.KeepReleaseWatchesKey;

    /// Whether this inventory watch asks for release watches of the images it observes.
    public static bool CreatesRequested(InventoryWatchConfiguration watch)
    {
        return ParameterText.IsEnabled(watch.Parameters.GetValueOrDefault(CreateParameter));
    }

    /// Whether this inventory watch asks for the release watches it created to survive an image
    /// disappearing from the cluster.
    public static bool KeepsUnobserved(InventoryWatchConfiguration watch)
    {
        return ParameterText.IsEnabled(watch.Parameters.GetValueOrDefault(KeepParameter));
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

    /// The release watches this inventory watch created for images it no longer observes, as configurations
    /// ready to remove. This is the other half of asking for release watches: an image the cluster stops
    /// running stops having a watch, which is what keeps the release feed from covering images that are
    /// gone. Only watches linked to this inventory watch are candidates, so a watch made by hand - or one
    /// the person editing has since pointed somewhere else - stays.
    public static List<ReleaseWatchConfiguration> NoLongerObserved(
        InventoryWatchConfiguration watch,
        IReadOnlyList<InventoryVersion> observed,
        IReadOnlyList<ReleaseWatchConfiguration> existingWatches)
    {
        if (!CreatesRequested(watch) || KeepsUnobserved(watch))
        {
            return [];
        }

        // Read the same way the images of a scan are read, so "still observed" is one question with one
        // answer however the cluster spells the reference.
        var stillRunning = observed
            .Select(entry => ImageOf(entry.Name))
            .OfType<TrackedImage>()
            .ToHashSet();

        var leftovers = new List<ReleaseWatchConfiguration>();

        foreach (var existing in existingWatches)
        {
            if (!LinksTo(existing, watch))
            {
                continue;
            }

            // A watch the person editing turned into another kind of watch is theirs by now: the link says
            // who made it, not that someone still owes it to this cluster.
            if (existing.Type != OciReleaseSource.TypeName)
            {
                continue;
            }

            // Read the same way an oci source reads it, so "what this watch tracks" cannot be spelled
            // differently from what the watch itself asks for. A watch the person editing left without a
            // registry or an image names nothing this scan could compare with, so it is theirs to keep.
            var image = TrackedImageOf(existing);

            if (image == null || stillRunning.Contains(image))
            {
                continue;
            }

            leftovers.Add(existing);
        }

        return leftovers;
    }

    private static bool LinksTo(ReleaseWatchConfiguration watch, InventoryWatchConfiguration inventory)
    {
        // An inventory watch that has no key yet links nothing, which is what keeps an unsaved watch from
        // claiming the watches that carry no link.
        return inventory.Id != Guid.Empty && watch.CreatedByInventoryWatchId == inventory.Id;
    }

    private static TrackedImage? TrackedImageOf(ReleaseWatchConfiguration watch)
    {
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
            // The inventory watch this comes from, which is what a later scan removes it by when the
            // image stops being observed.
            CreatedByInventoryWatchId = LinkedIdOf(watch),
            Parameters = new Dictionary<string, string>
            {
                [OciReleaseParameters.RegistryKey] = image.Registry,
                [OciReleaseParameters.ImageKey] = image.Repository,
                // No range: nobody writing the inventory watch knows which versions of this image they care
                // about, so the watch reports the tags its registry answers with and is narrowed from the UI
                // afterwards if that is too many. A range someone does type later is asked about each tag, so
                // a tag that is not a version is simply not in it.
                [OciReleaseParameters.VersionKey] = string.Empty,
                // The inventory watch's own answer about pre-releases carries over to what it creates.
                [OciReleaseParameters.IncludePrereleaseKey] = IncludePrereleaseOf(watch),
            },
        };
    }

    private static Guid? LinkedIdOf(InventoryWatchConfiguration watch)
    {
        // A watch that has not been saved yet has no key to leave on the watches it creates; a scan only
        // ever works with a saved one, which is where the repository gave it its id.
        return watch.Id == Guid.Empty ? null : watch.Id;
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
