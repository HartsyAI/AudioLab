using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>Checks the common scale and scroll offsets used for arrangement navigation.</summary>
public sealed class TimelineZoomTests
{
    /// <summary>A distant marker cannot create an unbounded number of labels or overlap them when fitted.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(0.001)]
    public void LongTimeRulersStayWithinTheGridBudget(double scale)
    {
        TimelineGeometry geometry = new(scale);
        double[] ticks = [.. TimeTicks.Times(geometry, 1_000_000)];
        Assert.InRange(ticks.Length, 2, BarGrid.MaximumBars);
        Assert.Equal(0, ticks[0]);
        Assert.True(geometry.Width(ticks[1]) >= 64);
        Assert.True(ticks[^1] + ticks[1] > 1_000_000);
    }

    /// <summary>Extending the same project at high zoom must keep the last marker reachable without losing Follow.</summary>
    [Fact]
    public void LaterEditsKeepTheFullTimelineWithinLayoutLimits()
    {
        TimelineZoom zoom = new() { Follow = true };
        for (int step = 0; step < 4; step++)
        {
            zoom.Change(1, 800, 48, 0, 0);
        }
        Assert.Equal(544, zoom.Geometry.PixelsPerSecond);
        zoom.Limit(1_000_000);
        Assert.Equal(8_000_000, zoom.Geometry.Width(1_000_000));
        Assert.True(zoom.Follow);
        zoom.Limit(48);
        Assert.Equal(8, zoom.Geometry.PixelsPerSecond);
    }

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
