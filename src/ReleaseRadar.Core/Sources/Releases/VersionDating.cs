using System;
using System.Collections.Generic;
using System.Linq;

namespace ReleaseRadar.Core.Sources.Releases;

/// One version a watch has already reported and still wants the published date of. The watch is named rather
/// than the image: a version is dated through the watch that found it, and that watch may since have been
/// edited into another image, deleted, or switched dating off - all of which the drain checks against the
/// store before it asks (see `ReleaseScanService`).
public record UndatedVersion(Guid WatchId, string Version);

/// The versions whose published dates a scan did not wait for, kept between scans so the asking continues
/// after the scan that reported them has already finished. Dating an `oci` version costs at least one manifest
/// request - one more per multi-platform image, which is the majority for any popular one - so a watch over
/// a hundred versions would pay a hundred requests per scan, which is how a registry starts answering `429`.
/// A scan reports its versions at once and puts them all here; the drain works through bounded batches until
/// the queue is empty or the registry says it is full, leaves what the registry would not answer for to the
/// next pass, and gives up on a version it has asked about `MaxAttempts` times, which leaves that version with
/// no published date at all: nothing invented for it, and no version lost over it.
public sealed class VersionDatingQueue
{
    // One batch per go. Large enough that a watch's backlog catches up within a pass or two, small enough
    // that no go spends most of its requests asking one registry about dates. The drain takes this repeatedly
    // within one pass, so the whole queue is worked through - a batch is a bound on what one ask costs, not on
    // how much of the queue gets asked about.
    public const int BatchSize = 25;

    // How often one version may be asked about before it is given up on. A registry that refuses a manifest
    // does not change its mind between scans.
    public const int MaxAttempts = 3;

    // Versions nobody is going to date. Generous because a dropped version is never queued again: the version
    // itself is stored, so `IsNewAsync` answers it as known and no later scan offers it a second trip through
    // this queue. A backlog this big is one wide watch's first scan or a registry that has been refusing for
    // `MaxAttempts` passes, and the oldest are dropped - the same order the drain works in.
    public const int Capacity = 5_000;

    private readonly object _gate = new();

    // Scans are serialised and the queue is worked through beside them, so it is guarded rather than assumed
    // single threaded. A lock is enough: nothing in here waits on anything.

    private Queue<(Guid, string)> _order = new();

    // Which versions are sitting in the queue right now. A version a pass took out and could not answer comes
    // back with `Requeue`, which has to be able to tell it is not already waiting - and keeping its attempt
    // count next to it is what ends the asking.
    private readonly HashSet<(Guid, string)> _queued = new();

    private readonly Dictionary<(Guid, string), int> _attempts = new();

    public int Pending
    {
        get
        {
            lock (_gate)
            {
                return _order.Count;
            }
        }
    }

    /// Adds the versions that still want a date, leaving any already waiting where it is in the order: the
    /// periodic loop scans the same watches over and over, and a version somebody asked for once must not be
    /// queued a hundred times.
    public void Enqueue(IEnumerable<UndatedVersion> versions)
    {
        Add(versions, 0);
    }

    /// Adds back the versions a pass asked about and could not answer - the read was refused, or the registry
    /// answered `429` and the pass stopped rather than pushing further. Counting the attempt is what ends it.
    public void Requeue(IEnumerable<UndatedVersion> versions)
    {
        Add(versions, 1);
    }

    /// Drops versions the drain has no reason to ask about after all: the watch that found them is gone, or
    /// no longer asks for dates. They keep whatever published date they already carry, which for a watch that
    /// asked for dates is none.
    public void Forget(IEnumerable<UndatedVersion> versions)
    {
        lock (_gate)
        {
            foreach (var version in versions)
            {
                Drop((version.WatchId, version.Version));
            }
        }
    }

    /// The next batch to work through, removed from the queue as it is handed over. A version that cannot be
    /// dated this pass comes back only if the pass says so, with `Requeue`.
    public List<UndatedVersion> Take(int limit = BatchSize)
    {
        lock (_gate)
        {
            var taken = new List<UndatedVersion>();
            while (taken.Count < limit && _order.Count > 0)
            {
                var key = _order.Dequeue();
                _queued.Remove(key);
                taken.Add(new UndatedVersion(key.Item1, key.Item2));
            }

            return taken;
        }
    }

    private void Add(IEnumerable<UndatedVersion> versions, int attempt)
    {
        lock (_gate)
        {
            foreach (var version in versions)
            {
                var key = (version.WatchId, version.Version);
                var spent = _attempts.GetValueOrDefault(key) + attempt;

                if (spent >= MaxAttempts)
                {
                    // Asked about as many times as this version gets, and never again: it keeps no published
                    // date, which is what the scan reported it with.
                    Drop(key);
                    continue;
                }

                _attempts[key] = spent;

                // Waiting already, or out with a pass that is deciding whether to put it back. A version already
                // in line is left where it is rather than queued twice for the same pass.
                if (!_queued.Contains(key))
                {
                    _order.Enqueue(key);
                    _queued.Add(key);
                }
            }

            while (_order.Count > Capacity)
            {
                Drop(_order.Peek());
            }
        }
    }

    private void Drop((Guid, string) key)
    {
        _attempts.Remove(key);
        _queued.Remove(key);
        _order = new Queue<(Guid, string)>(_order.Where(entry => entry != key));
    }
}
