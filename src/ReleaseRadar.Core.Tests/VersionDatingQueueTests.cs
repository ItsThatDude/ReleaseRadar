using System;
using System.Linq;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

// The backlog between a scan that reported its versions and the pass that dates them: what a version is asked
// about, how often, and when it is given up on. The registry's side of this - a `429`, a spent window - is
// pinned down in `OciReleaseSourceTests`; what is pinned down here is that a version nobody can date stops
// costing requests, and that a version somebody scans over a hundred times is queued once.
public class VersionDatingQueueTests
{
    private static Guid Watch = new("0a995348-2d04-4f2f-9016-8a2c00000001");
    private static Guid Other = new("0a995348-2d04-4f2f-9016-8a2c00000002");

    [Fact]
    public void A_pass_works_one_bounded_batch_at_a_time()
    {
        // Dating one version costs at least one request, so a pass is bounded: a watch over a thousand versions
        // would otherwise spend most of its scan interval asking one registry about dates it has no use for,
        // which is how a watch is carried into a rate limit.
        var queue = new VersionDatingQueue();
        queue.Enqueue([.. Enumerable.Range(0, VersionDatingQueue.BatchSize + 5).Select(index => At(Watch, $"1.{index}.0"))]);

        var batch = queue.Take();

        Assert.Equal(VersionDatingQueue.BatchSize, batch.Count);
        Assert.Equal(5, queue.Pending);

        var rest = queue.Take();

        Assert.Equal(5, rest.Count);
        Assert.Equal(0, queue.Pending);
    }

    [Fact]
    public void A_version_is_queued_once_however_often_a_scan_reports_it()
    {
        // The periodic loop scans the same watches on its interval, and a version a registry keeps reporting
        // without a date would otherwise be asked about again and again from the same queue, crowding out
        // versions nobody has dated yet.
        var queue = new VersionDatingQueue();

        queue.Enqueue([At(Watch, "1.0.0"), At(Watch, "1.0.0")]);
        queue.Enqueue([At(Watch, "1.0.0")]);

        Assert.Equal(1, queue.Pending);
        Assert.Equal([At(Watch, "1.0.0")], queue.Take());
    }

    [Fact]
    public void A_version_wants_a_date_in_the_order_it_was_reported()
    {
        // Oldest first, which is the order a reader of a feed sees versions in: a backlog this big is either
        // old or made of watches nobody looks at, and the same order is what `Capacity` drops from.
        var queue = new VersionDatingQueue();

        queue.Enqueue([At(Watch, "1.2.0"), At(Watch, "1.0.0")]);
        queue.Enqueue([At(Other, "3.1.4")]);

        Assert.Equal([At(Watch, "1.2.0"), At(Watch, "1.0.0"), At(Other, "3.1.4")], queue.Take());
    }

    [Fact]
    public void A_version_gives_up_after_being_asked_about_its_attempts()
    {
        // A pass that could not answer puts the version back with `Requeue` - a registry that answered `429`,
        // or refused the manifest, or was not reached at all - and counting those tries is what ends the
        // asking: a registry that refuses a version does not change its mind between scans, and a version that
        // keeps coming back costs a request per interval forever for a date that is never going to arrive.
        var queue = new VersionDatingQueue();
        queue.Enqueue([At(Watch, "1.0.0")]);

        for (var attempt = 0; attempt < VersionDatingQueue.MaxAttempts; attempt++)
        {
            var batch = queue.Take();

            // Still waiting, and still asked about, right up until the last try runs out.
            Assert.Equal([At(Watch, "1.0.0")], batch);

            queue.Requeue(batch);
        }

        Assert.Equal(0, queue.Pending);
        Assert.Empty(queue.Take());

        // A version dropped and reported again gets its tries again: a watch somebody edited into another image,
        // or a registry that came back up, is a fair reason to ask - what is bounded is the tries at a version
        // that cannot be dated, not the fact that a version was ever asked about.
        queue.Enqueue([At(Watch, "1.0.0")]);

        for (var attempt = 0; attempt < VersionDatingQueue.MaxAttempts; attempt++)
        {
            Assert.Equal([At(Watch, "1.0.0")], queue.Take(1));
            queue.Requeue([At(Watch, "1.0.0")]);
        }

        Assert.Equal(0, queue.Pending);
    }

    [Fact]
    public void A_version_whose_watch_stopped_asking_is_dropped_rather_than_asked()
    {
        // The watch a queued version is dated through may since the scan have been deleted, edited into another
        // type, or told its dates are not wanted - all of which the drain sees when it reads the watch again
        // from the store, and all of which are answered here by dropping the version rather than re-adding it
        // with an attempt counted.
        var queue = new VersionDatingQueue();
        queue.Enqueue([At(Watch, "1.0.0"), At(Watch, "1.1.0")]);

        var batch = queue.Take(1);

        queue.Forget(batch);

        Assert.Equal(1, queue.Pending);
        Assert.Equal([At(Watch, "1.1.0")], queue.Take());

        // A version already out of the queue is not put back by forgetting it.
        queue.Forget([At(Other, "3.1.4")]);
        Assert.Equal(0, queue.Pending);
    }

    [Fact]
    public void A_backlog_beyond_its_capacity_drops_what_nobody_is_waiting_for()
    {
        // A queue left to grow is watches nobody looks at, and a request per version per interval is what
        // carries them into a registry's rate limit for a date nobody reads: past its capacity the oldest
        // waiting versions are dropped, which is the same order a pass works in.
        var queue = new VersionDatingQueue();

        queue.Enqueue([.. Enumerable.Range(0, VersionDatingQueue.Capacity + 20).Select(index => At(Watch, $"1.{index}.0"))]);

        Assert.Equal(VersionDatingQueue.Capacity, queue.Pending);

        // The dropped ones are the ones that were waiting longest.
        Assert.Equal("1.20.0", queue.Take(1).Single().Version);
    }

    private static UndatedVersion At(Guid watch, string version)
    {
        return new UndatedVersion(watch, version);
    }
}
