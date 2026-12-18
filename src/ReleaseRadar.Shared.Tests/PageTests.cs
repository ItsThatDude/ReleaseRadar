using System.Text.Json;
using System.Text.Json.Nodes;

namespace ReleaseRadar.Shared.Tests;

public class PageTests
{
    // The web defaults are what the endpoints answer with, so this is the shape a client reads: the
    // page's own numbers next to the rows they describe, camelCase like every other field on the wire.
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static JsonObject WireOf(Page page)
    {
        // Handed over as an <c>object</c> so the serializer reads the value's own type: the rows a page
        // carries are what the endpoints answer with, and a page of them is still a page.
        return JsonNode.Parse(JsonSerializer.Serialize((object)page, Web))!.AsObject();
    }

    [Fact]
    public void A_page_answers_the_wire_with_the_feed_it_was_asked_for()
    {
        var page = WireOf(new Page<string>(["v9.4.0", "v9.3.0"], 2, 2, 5));

        Assert.Equal("v9.4.0", page["items"]!.AsArray()[0]!.GetValue<string>());
        Assert.Equal(2, page["take"]!.GetValue<int>());
        Assert.Equal(2, page["skip"]!.GetValue<int>());
        Assert.Equal(5, page["total"]!.GetValue<int>());
        Assert.True(page["hasMore"]!.GetValue<bool>());
    }

    [Fact]
    public void A_page_keeps_its_way_of_moving_to_itself()
    {
        // The places a page can move to are the caller's own to work out, or the Link headers of the endpoint
        // that answered it: neither is something to send back inside a body the client already holds.
        var page = WireOf(Page.Empty);

        Assert.Null(page["nextSkip"]);
        Assert.Null(page["hasPrevious"]);
        Assert.Null(page["range"]);
        Assert.Null(page["count"]);
    }

    [Fact]
    public void A_page_that_is_neither_first_nor_last_moves_both_ways()
    {
        var middle = new Page<string>(["v9.4.0"], 50, 50, 120);

        Assert.True(middle.HasMore);
        Assert.True(middle.HasPrevious);

        // The page after starts after the last row this one held - a short page included, which is what
        // keeps a reader walking the feed from repeating a row - and a step back is a whole page back.
        Assert.Equal(51, middle.NextSkip);
        Assert.Equal(0, middle.PreviousSkip);

        var last = new Page<string>(["v9.1.0"], 50, 100, 101);

        Assert.False(last.HasMore);
        Assert.Equal(101, last.NextSkip);
        Assert.Equal(50, last.PreviousSkip);

        // A feed with nothing recorded offers neither direction, and says so plainly.
        Assert.False(Page.Empty.HasMore);
        Assert.False(Page.Empty.HasPrevious);
        Assert.Equal("Nothing recorded", Page.Empty.Range);
    }
}
