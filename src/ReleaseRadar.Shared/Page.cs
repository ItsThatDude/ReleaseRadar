using System.Text.Json.Serialization;

namespace ReleaseRadar.Shared;

/// Where one page of a version feed sits in the whole, without the rows it carries: a page is asked to
/// say where it is as often as it is asked what it holds. The numbers a page answers with are the ones the
/// feed actually used, not the ones the caller asked for - a <c>take</c> left out comes back as the page
/// size this feed settled on, and a <c>skip</c> past the end of a feed that has since shrunk, a watch
/// deleted since someone linked to its last page, comes back as the last row that is still there rather than
/// as a page holding none. A caller that reads these numbers instead of keeping its own therefore cannot be
/// moved out of step with the store.
///
/// On the wire that is <c>{ items, take, skip, total, hasMore }</c>: the places a page can move to travel
/// as <c>Link</c> headers from the paged endpoints instead, and <c>Range</c> is for a page to say out loud
/// what it is showing.
public class Page
{
    public Page(int take, int skip, int total, int count)
    {
        Take = take;
        Skip = skip;
        Total = total;
        Count = count;
    }

    /// The page size, which is what a step back moves by.
    public int Take { get; }

    /// How many rows this page starts after, counted from the start of the feed.
    public int Skip { get; }

    /// Everything this feed has, which is what tells a page whether there is another one after it.
    public int Total { get; }

    /// The rows this page holds, which a caller can count in the items it was given: only the feed's own
    /// numbers are worth answering again with.
    [JsonIgnore]
    public int Count { get; }

    /// Something is recorded past this page.
    public bool HasMore => Skip + Count < Total;

    /// This is not the first page, so there is one before it.
    [JsonIgnore]
    public bool HasPrevious => Skip > 0;

    /// The <c>skip</c> to ask the feed with for the page after this one. It starts after the last row this
    /// page held, so a page that came back short repeats no row and leaves no row out.
    [JsonIgnore]
    public int NextSkip => Skip + Count;

    /// The <c>skip</c> for the page before this one, a whole page back.
    [JsonIgnore]
    public int PreviousSkip => Math.Max(Skip - Take, 0);

    /// Which part of the feed is on show: <c>Showing 51-100 of 123</c>.
    [JsonIgnore]
    public string Range
    {
        get
        {
            if (Total == 0)
            {
                return "Nothing recorded";
            }

            if (Count == 0)
            {
                return $"Nothing on this page of {Total}";
            }

            return $"Showing {Skip + 1}-{Skip + Count} of {Total}";
        }
    }

    /// A feed with nothing recorded in it at all, which is what an empty watch answers with.
    public static Page Empty => new(0, 0, 0, 0);
}

/// <see cref="Page"/> plus the rows it carries. This is the shape the paged feed endpoints answer with, so
/// the page's own numbers travel next to the versions they describe.
public class Page<T> : Page
{
    public Page(List<T> items, int take, int skip, int total)
        : base(take, skip, total, items.Count)
    {
        Items = items;
    }

    public List<T> Items { get; }

    /// Hides <see cref="Page.Empty"/> on purpose: an empty feed of this type, which is what a page starts
    /// its fields with before it has asked the feed anything.
    public new static Page<T> Empty => new([], 0, 0, 0);
}
