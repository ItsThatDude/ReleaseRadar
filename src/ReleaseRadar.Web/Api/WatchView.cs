using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Web.Api;

/// Wire shape for a watch configuration. Deliberately not the entity itself: the payload
/// stays small and stable, and entities never leave the data layer.
public record WatchView(
    Guid Id,
    string Name,
    string Type,
    Dictionary<string, string> Parameters);

public static class WatchViews
{
    public static WatchView From(ReleaseWatchConfiguration config)
    {
        return new WatchView(config.Id, config.Name, config.Type, new Dictionary<string, string>(config.Parameters));
    }

    public static WatchView From(InventoryWatchConfiguration config)
    {
        return new WatchView(config.Id, config.Name, config.Type, new Dictionary<string, string>(config.Parameters));
    }
}

/// Body of the create/update watch calls.
public record WatchRequest(string Name, string Type, Dictionary<string, string>? Parameters);
