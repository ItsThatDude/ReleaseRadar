using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class TagRangeTests
{
    // What a registry answers an image with, and what a repository tags a release with: versions among names
    // nobody wrote as one, and a pre-release. A watch's range is asked about every one of them.
    private static readonly List<string> Tags = ["1.29.0", "latest", "1-alpine", "2.0.0", "2.1.0-rc1"];

    [Fact]
    public void TagRange_KeepsTheVersionsInItsRangeAndNothingElse()
    {
        // Act
        var kept = Kept("2.*", false);

        // Assert
        // A name nobody wrote as a version is out of the range rather than a version the range failed to read:
        // one such tag cannot end the scan of a watch that is otherwise answering fine.
        Assert.Equal(["2.0.0"], kept);
    }

    [Fact]
    public void TagRange_ReadsAPreReleaseOnlyWhenTheWatchAsksForOne()
    {
        // Act & Assert
        Assert.Equal(["2.0.0"], Kept("2.*", false));
        Assert.Equal(["2.0.0", "2.1.0-rc1"], Kept("2.*", true));
    }

    [Fact]
    public void TagRange_DropsTheNamesEvenFromARangeThatAsksForEverything()
    {
        // Act
        var kept = Kept("*", false);

        // Assert
        // A range of `*` is not "every tag": it asks for versions, and the answer is the versions it is given.
        Assert.Equal(["1.29.0", "2.0.0"], kept);
    }

    private static List<string> Kept(string range, bool includePrerelease)
    {
        var semver = new SemanticVersioning.Range(range);

        return Tags.Where(tag => TagRange.Satisfies(semver, tag, includePrerelease)).ToList();
    }
}
