namespace ReleaseRadar.Shared;

/// Outcome of one scan, returned by both the worker loops and the "scan now" API endpoints.
public class ScanSummary
{
    public int Watches { get; set; }
    public int NewEntries { get; set; }
    public int WithoutSource { get; set; }

    // Release watches an inventory scan created for the images it observed (see OciReleaseWatches).
    // A release scan never fills this in.
    public int CreatedWatches { get; set; }

    // Release watches an inventory scan removed because the image they were created for stopped being
    // observed by the inventory watch that made them (see OciReleaseWatches). A watch asking for
    // keepReleaseWatches keeps what it made, so it never has any to remove.
    public int RemovedWatches { get; set; }

    public ScanSummary(int watches)
    {
        Watches = watches;
    }
}
