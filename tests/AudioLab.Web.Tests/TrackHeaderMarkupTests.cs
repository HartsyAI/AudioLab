using AudioLab.Core.Model;
using AudioLab.Web.Components;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace AudioLab.Web.Tests;

/// <summary>What a track header offers to the keyboard and says to assistive technology, and what the selection keeps.</summary>
public sealed class TrackHeaderMarkupTests
{
    private static Task<RenderedMarkup> HeaderAsync(bool editable, string? reason)
    {
        return RenderedMarkup.OfAsync<TrackHeader>(new Dictionary<string, object?>
        {
            ["Track"] = Song.NewTrack("t1"),
            ["Height"] = 64.0,
            ["ColorToken"] = "var(--track-1)",
            ["Editable"] = editable,
            ["Reason"] = reason,
        });
    }

    /// <summary>A header that cannot edit says why in the title of every toggle, and its R and I say what they wait for.</summary>
    [Fact]
    public async Task AHeaderThatCannotEditSaysWhyInTheTitleOfEveryToggle()
    {
        RenderedMarkup header = await HeaderAsync(false, "Reconnecting to the server.");

        string[] titles = header.Values("title");

        Assert.Equal(2, titles.Count(title => title == "Reconnecting to the server."));
        Assert.Equal(2, titles.Count(title => title.Contains("audio engine", StringComparison.Ordinal)));
    }

    /// <summary>The header is a list item, and its name is a button, so the keyboard can reach the track.</summary>
    [Fact]
    public async Task TheHeaderIsAListItemAndItsNameIsAButtonTheKeyboardCanReach()
    {
        RenderedMarkup header = await HeaderAsync(true, null);

        Assert.Contains("listitem", header.Values("role"));
        Assert.Contains(header.Values("title"), title => title.StartsWith("Select ", StringComparison.Ordinal));
        Assert.Contains("button", header.Values("type"));
    }

    /// <summary>The header sends the track's pan, follows updates and hides the knob at compact heights.</summary>
    [Fact]
    public async Task PanFollowsTheTrackAndEditsOnlyFromTheFullHeader()
    {
        Track track = Song.NewTrack("t1");
        TaskCompletionSource<(TrackId Id, double Pan)> sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Dictionary<string, object?> parameters = new()
        {
            ["Track"] = track,
            ["Height"] = 64.0,
            ["ColorToken"] = "var(--track-1)",
            ["Editable"] = true,
            ["OnPan"] = EventCallback.Factory.Create<(TrackId, double)>(new object(), value => sent.SetResult(value)),
        };
        RenderedMarkup header = await RenderedMarkup.StartAsync<TrackHeader>(parameters);
        Assert.Contains("C", header.Values("aria-valuetext"));
        await header.RaiseAsync("onkeydown", new KeyboardEventArgs { Key = "ArrowLeft" });
        (TrackId id, double pan) = await sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(track.Id, id);
        Assert.True(pan < 0);
        parameters["Track"] = track with { Pan = 0.5 };
        await header.RenderAgainAsync(parameters);
        Assert.Equal("R50", header.Values("aria-valuetext")[^1]);
        // RenderedMarkup retains prior attributes, so inspect a fresh compact header.
        parameters["Height"] = 30.0;
        RenderedMarkup compact = await RenderedMarkup.OfAsync<TrackHeader>(parameters);
        Assert.Empty(compact.Values("aria-valuetext"));
    }

    /// <summary>A clip that moved to another track is still the selection, on its new track.</summary>
    [Fact]
    public void AClipThatMovedToAnotherTrackIsStillTheSelection()
    {
        SessionSelection selection = new();
        selection.SelectClip(TrackId.From("t1"), ClipId.From("a"));
        ProjectDocument after = Song.Empty().With(Song.NewTrack("t1"), Song.NewTrack("t2", 64, Song.Audio("a", 0, 2)));

        selection.Prune(after);

        Assert.Equal(TrackId.From("t2"), selection.Track);
        Assert.Equal(ClipId.From("a"), selection.Clip);
    }

    /// <summary>The command key is named as the user knows it.</summary>
    [Fact]
    public void TheCommandKeyIsNamedAsTheUserKnowsIt()
    {
        string before = Shortcut.CommandKey;
        try
        {
            Assert.Equal("Ctrl+Z", Shortcuts.Undo.Display);
            Shortcut.CommandKey = "Cmd";
            Assert.Equal("Cmd+Shift+Z", Shortcuts.Redo.Display);
        }
        finally
        {
            Shortcut.CommandKey = before;
        }
    }
}
