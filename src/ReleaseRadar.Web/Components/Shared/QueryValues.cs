namespace ReleaseRadar.Web.Components.Shared;

/// The edit forms are reached with <c>?id=&lt;guid&gt;</c>, so the watch id has to come
/// back out of the current URL.
public static class QueryValues
{
    public static Guid? IdFromQuery(string rawUri, string key = "id")
    {
        var value = FromQuery(rawUri, key);

        return value is null ? null : Guid.TryParse(value, out var id) ? id : null;
    }

    /// A number out of the query, which is how a page of a version feed is opened:
    /// <c>/releases?take=25&skip=50</c>. Nothing that is not a number is no answer at all, so the caller
    /// decides - and a feed asked for no page size answers with the one it uses.
    public static int? IntFromQuery(string rawUri, string key)
    {
        var value = FromQuery(rawUri, key);

        return value is null ? null : int.TryParse(value, out var number) ? number : null;
    }

    /// The address this page would have at another place in the same feed: the path is left exactly as the
    /// current address has it - it may well be relative, which is how a page names itself before it is
    /// interactive - and only what follows the <c>?</c> is replaced. Spelled the way the paged endpoints spell
    /// the <c>Link</c> headers they hand out, so the address of a page is something to hand to anyone - a
    /// bookmark, a curl call - and not only something a browser gets to while it is on the way there.
    public static string PageUri(string rawUri, int take, int skip)
    {
        return $"{rawUri.Split('?').First()}?take={take}&skip={skip}";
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
