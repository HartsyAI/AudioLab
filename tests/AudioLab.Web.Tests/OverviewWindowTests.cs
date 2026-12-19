using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>Converting between the overview and scrolled lanes preserves the pointer anchor.</summary>
public sealed class OverviewWindowTests
{
    /// <summary>The same grab stays under the pointer during a drag, including at either limit.</summary>
    [Fact]
    public void DragPreservesGrabAndClicksOutsideCentreTheWindow()
    {
        OverviewWindow window = OverviewWindow.From(400, 200, 1600);
        Assert.Equal(0.25, window.Left);
        Assert.Equal(0.125, window.Width);
        double grab = window.Grab(0.275);
        Assert.Equal(400, window.Scroll(0.275, grab, 1600), 8);
        Assert.Equal(800, window.Scroll(0.525, grab, 1600), 8);
        Assert.Equal(0, window.Scroll(0, grab, 1600));
        Assert.Equal(1400, window.Scroll(1, grab, 1600));
        Assert.Equal(1100, window.Scroll(0.75, window.Grab(0.75), 1600));
    }

    /// <summary>At fit or after a resize the map cannot place the visible window beyond the content.</summary>
    [Fact]
    public void FitAndResizeClampTheWindow()
    {
        OverviewWindow fit = OverviewWindow.From(300, 1200, 800);
        Assert.Equal(new OverviewWindow(0, 1), fit);
        Assert.Equal(0, fit.Scroll(0.9, fit.Grab(0.2), 800));
        Assert.Equal(new OverviewWindow(0.5, 0.5), OverviewWindow.From(600, 400, 800));
    }
}
