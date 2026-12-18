using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Web.Api;

/// Wire shape for a watch configuration. Deliberately not the entity itself: the payload
/// stays small and stable, and entities never leave the data layer.
public record WatchView(
    Guid Id,
    string Name,
    string Type,
    Dictionary<string, string> Parameters,

    // Which inventory watch created this release watch, when a scan did (see OciReleaseWatches). Only
    // ever filled in for a release watch, and read-only here: the create and update bodies carry no
    // link, so a watch made through the API or a form is nobody's to remove.
    Guid? CreatedByInventoryWatchId);

public static class WatchViews
{
    public static WatchView From(ReleaseWatchConfiguration config)
    {
        return new WatchView(
            config.Id,
            config.Name,
            config.Type,
            new Dictionary<string, string>(config.Parameters),
            config.CreatedByInventoryWatchId);
    }

    public static WatchView From(InventoryWatchConfiguration config)
    {
        return new WatchView(config.Id, config.Name, config.Type, new Dictionary<string, string>(config.Parameters), null);
    }
}

/// Body of the create/update watch calls.
public record WatchRequest(string Name, string Type, Dictionary<string, string>? Parameters);
