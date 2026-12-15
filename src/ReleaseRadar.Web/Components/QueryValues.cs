namespace ReleaseRadar.Web.Components;

/// The edit forms are reached with <c>?id=&lt;guid&gt;</c>, so the watch id has to come
/// back out of the current URL.
public static class QueryValues
{
    public static Guid? IdFromQuery(string rawUri, string key = "id")
    {
        var value = FromQuery(rawUri, key);

        return value is null ? null : Guid.TryParse(value, out var id) ? id : null;
    }

    public static string? FromQuery(string rawUri, string key)
    {
        var query = rawUri.Split('?').Last();

        foreach (var pair in query.Split('&'))
        {
            var separator = pair.IndexOf('=');

            if (separator > 0 && pair[..separator] == key)
            {
                return Uri.UnescapeDataString(pair[(separator + 1)..]);
            }
        }

        return null;
    }
}
