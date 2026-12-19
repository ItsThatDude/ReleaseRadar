namespace ReleaseRadar.Shared.Tests;

/// The filter a paged feed is cut by, and the pairs it travels in when a page is addressed: the API handler
/// reads the same two names as query parameters as the UI reads out of its own location bar, so this is where
/// a filtered page cannot drift into a different feed half way along it.
public class FeedFilterTests
{
    [Fact]
    public void Empty_narrows_nothing()
    {
        var filter = FeedFilter.Empty;

        Assert.False(filter.Narrows);
        Assert.Null(filter.WatchId);
        Assert.Null(filter.SourceType);

        // A feed with nothing left out of it is addressed as though nothing were left out.
        Assert.Equal(string.Empty, filter.Query);
    }

    [Fact]
    public void From_answers_a_watch_that_is_not_one_as_no_watch_at_all()
    {
        // The address bar is editable and a query parameter is user input, which is answered the way a take
        // that is not a number is answered: with no filter, not with a fault.
        var filter = FeedFilter.From("oci", "not-a-guid");

        Assert.Null(filter.WatchId);
        Assert.Equal("oci", filter.SourceType);
        Assert.True(filter.Narrows);

        // Only the half that means something travels, so the page this comes from is still a page of the
        // `oci` feed rather than of a feed narrowed to nothing.
        Assert.Equal("type=oci", filter.Query);
    }

    [Fact]
    public void From_answers_a_type_of_nothing_as_the_versions_no_watch_answers_a_type_for()
    {
        // A blank is a pair that is there and says the type is nothing, which is a different question from
        // a pair that is not there at all: the feed this keeps is the versions whose watch is not there to
        // answer a type - see `FeedFilter.WithoutSource` and the store behind it.
        var filter = FeedFilter.From("   ", null);

        Assert.True(filter.Narrows);
        Assert.Equal(string.Empty, filter.SourceType);
        Assert.Equal("type=", filter.Query);

        // And the address that spells it comes back as the same feed, rather than as the whole one.
        Assert.Equal(filter, FeedFilter.From("", null));
        Assert.Equal(filter, FeedFilter.WithoutSource);
    }

    [Fact]
    public void From_leaves_a_source_type_that_is_not_there_out_altogether()
    {
        Assert.False(FeedFilter.From(null, null).Narrows);
        Assert.Equal(string.Empty, FeedFilter.From(null, null).Query);

        // A type written with spaces around it is the type it spells.
        Assert.Equal("nginx", FeedFilter.From(" nginx ", null).SourceType);
    }

    [Fact]
    public void From_reads_back_the_query_Query_answers_with()
    {
        var id = Guid.NewGuid();

        // A page re-reads the address it was opened with, so both halves have to survive the round trip -
        // escaped on the way out and unescaped on the way in, which is what keeps a page link from quietly
        // narrowing a feed to something else.
        var query = new FeedFilter(id, "a b").Query;

        Assert.Equal("type=a%20b&source=" + id, query);
        Assert.Equal(query, FeedFilter.From("a b", id.ToString()).Query);
        Assert.Equal(id, FeedFilter.From(null, id.ToString()).WatchId);
    }
}
