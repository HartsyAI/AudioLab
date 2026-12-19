using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>Checks the common scale and scroll offsets used for arrangement navigation.</summary>
public sealed class TimelineZoomTests
{
    /// <summary>Opening a different project never carries over Fit or Follow, even for a very long timeline.</summary>
    [Fact]
    public void ANewProjectStartsAtItsOwnScale()
    {
        TimelineZoom zoom = new() { Follow = true };
        zoom.Change(0, 800, 160, 0, 0);
        zoom.Reset(48);
        Assert.False(zoom.Follow);
        Assert.Equal(TimelineGeometry.Default, zoom.Geometry);
        zoom.Reset(1_000_000);
        zoom.Change(1, 800, 1_000_000, 0, 0);
        Assert.InRange(zoom.Geometry.Width(1_000_000), 800, 8_000_000);
    }

    /// <summary>A visible cursor stays under its pixel through a round trip.</summary>
    [Fact]
    public void ZoomAnchorsTheVisiblePlayhead()
    {
        TimelineZoom zoom = new();
        double left = zoom.Change(1, 800, 120, 100, 15);
        Assert.Equal(410, zoom.Geometry.X(15) - left);
        Assert.Equal(100, zoom.Change(-1, 800, 120, left, 15));
        Assert.Equal(TimelineGeometry.Default, zoom.Geometry);
    }

    /// <summary>When the cursor is off screen the middle time is preserved. Fit restores the origin.</summary>
    [Fact]
    public void FitIncludesTheWholeSpanAndDoesNotScrollPastIt()
    {
        TimelineZoom zoom = new();
        double left = zoom.Change(1, 800, 160, 960, 0);
        Assert.Equal(40, zoom.Geometry.Seconds(left + 400));
        Assert.Equal(0, zoom.Change(0, 800, 160, left, 0));
        Assert.Equal(800, zoom.Geometry.Width(160));
        Assert.Equal(0, zoom.Change(-1, 800, 160, 0, 0));
        Assert.Equal(800, zoom.Geometry.Width(160));
    }

    /// <summary>Paging is opt-in. The right edge triggers a page turn and a loop back can return to zero.</summary>
    [Fact]
    public void FollowTurnsPagesOnlyAtAnEdgeInEitherDirection()
    {
        TimelineZoom zoom = new();
        Assert.Null(zoom.Page(20, 0, 680));
        zoom.Follow = true;
        Assert.Null(zoom.Page(19.9, 0, 680));
        Assert.Equal(595, zoom.Page(20, 0, 680));
        Assert.Null(zoom.Page(20, 595, 680));
        Assert.Equal(0, zoom.Page(0, 595, 680));
    }
}
