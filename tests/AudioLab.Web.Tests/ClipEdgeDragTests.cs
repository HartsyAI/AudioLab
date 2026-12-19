using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Interop;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Web.Tests;

/// <summary>On-clip drags use the same fade and trim limits as the server.</summary>
public sealed class ClipEdgeDragTests
{
    /// <summary>A fade stops at its neighbour even if the pointer leaves the clip. Moving back cancels the edit.</summary>
    [Theory]
    [InlineData(ClipEdge.Start, 500, 3.25)]
    [InlineData(ClipEdge.End, -500, 3.5)]
    public void FadeStopsAtTheOtherEdge(ClipEdge edge, double delta, double expected)
    {
        AudioClip clip = Song.Audio("a", 1, 4) with { FadeIn = 0.5, FadeOut = 0.75 };
        ClipEdgeDrag drag = new(clip, edge, true, 11, new TimelineGeometry(100), new GridSnap(Song.Empty()));
        AudioClip preview = drag.Preview(11 + delta);
        Assert.Equal(4, preview.FadeIn + preview.FadeOut);
        Assert.Equal(expected, drag.Commit(11 + delta)!.Value.Value);
        Assert.Null(drag.Commit(11));
        Assert.Null(drag.Commit(13));
    }

    /// <summary>Trims honour the placement mode and use absolute timeline positions.</summary>
    [Theory]
    [InlineData(EditMode.Grid, 2.5, 4.5)]
    [InlineData(EditMode.Slip, 2.4, 4.6)]
    public void TrimPreviewMatchesTheEdit(EditMode mode, double left, double right)
    {
        ProjectDocument song = Song.Empty();
        song = song with { View = song.View with { EditMode = mode, Grid = "0.5s" } };
        AudioClip clip = Song.Audio("a", 2, 3);
        TimelineGeometry scale = new(100);
        ClipEdgeDrag start = new(clip, ClipEdge.Start, false, 100, scale, new GridSnap(song));
        ClipEdgeDrag end = new(clip, ClipEdge.End, false, 100, scale, new GridSnap(song));
        Assert.Equal(left, start.Commit(140)!.Value.Value, 6);
        Assert.Equal(right, end.Commit(60)!.Value.Value, 6);
        Assert.Equal(5, ClipRules.EndOf(start.Preview(140)), 6);
        Assert.Equal(2, end.Preview(60).Start);
    }

    /// <summary>Cancel discards the preview and the next drag starts from the saved value, even after scrolling.</summary>
    [Fact]
    public async Task CancellationDoesNotCommitOrLeakIntoTheNextFade()
    {
        TestPointer pointer = new();
        List<double> values = [];
        AudioClip clip = Song.Audio("a", 0, 4) with { FadeIn = 0.5 };
        ClipEditorActions actions = new()
        {
            Fade = (_, _, value) =>
            {
                values.Add(value);
                return Task.FromResult(EditResult.Applied(true, []));
            },
        };
        using HttpClient http = new() { BaseAddress = new Uri("http://example.test/") };
        RenderedMarkup render = await RenderedMarkup.StartAsync<ClipEdges>(new Dictionary<string, object?>
        {
            ["Document"] = Song.Empty().With(Song.NewTrack("t", 64, clip)),
            ["Audio"] = clip,
            ["Actions"] = actions,
            ["Geometry"] = new TimelineGeometry(100),
        }, services =>
        {
            services.AddSingleton<IPointerTracker>(pointer);
            services.AddSingleton<IElementMetrics>(pointer);
            SessionServices.Add(services, http);
        });
        try
        {
            ClipEdges edges = render.Component<ClipEdges>();
            PointerEventArgs press = new() { ClientX = 150 };
            await render.RunAsync(() =>
            {
                edges.Begin(ClipEdge.Start, true, press);
                pointer.Move(300, 30);
                pointer.Cancel();
            });
            Assert.Empty(values);
            await render.RunAsync(() =>
            {
                edges.Begin(ClipEdge.Start, true, press);
                pointer.Left -= 20;
                pointer.End(180, 30);
            });
            Assert.Equal(1, Assert.Single(values));
        }
        finally
        {
            render.TakeDown();
            await render.DisposeServicesAsync();
        }
    }

    private sealed class TestPointer : IPointerTracker, IElementMetrics
    {
        public bool Shift => false;

        public double Left { get; set; } = 100;

        public Action<double, double> Move { get; private set; } = null!;

        public Action<double, double> End { get; private set; } = null!;

        public Action Cancel { get; private set; } = null!;

        public (double Left, double Top)? Origin(string elementId) => (Left, 0);

        public bool IsOver(string elementId, double clientX, double clientY) => true;

        public void Begin(Action<double, double> move, Action<double, double> end, Action cancel) => (Move, End, Cancel) = (move, end, cancel);

        public void Stop()
        {
        }
    }
}
