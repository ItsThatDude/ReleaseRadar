namespace ReleaseRadar.Core.Sources.Releases;

public class ReleaseWatchConfiguration : Entity
{
    public string Name { get; set; } = default!;

    public string Type { get; set; } = default!;

    public Dictionary<string, string> Parameters { get; set; } = new();

    // The inventory watch that created this one, when a scan created it (see OciReleaseWatches). Empty
    // for a watch someone made by hand, which is what tells an inventory scan it has nothing to say
    // about this watch: only a watch still linked to an inventory watch can be removed when the image
    // that watch observed stops being observed.
    public Guid? CreatedByInventoryWatchId { get; set; } = null;
}
