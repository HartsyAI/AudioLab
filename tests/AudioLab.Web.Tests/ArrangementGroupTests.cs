using AudioLab.Core.Model;
using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>Group headers preserve document row numbers while hiding folded tracks from editing.</summary>
public sealed class ArrangementGroupTests
{
    /// <summary>A scattered group gets a single band. Hidden rows and the band's height cannot become clip targets.</summary>
    [Fact]
    public void FoldingKeepsOneHeaderAndSkipsAllMembers()
    {
        ProjectDocument song = Grouped(false);
        TrackLayout layout = TrackLayout.Of(song);
        Assert.Equal([0, 96, 160, 224], layout.Tops);
        Assert.Equal(288, layout.Total);
        Assert.Equal(-1, layout.RowAt(70));
        Assert.Equal(1, layout.RowAt(96));
        Assert.Equal("Band", Assert.Single(layout.Headers.OfType<TrackGroup>()).Name);
        Assert.Equal("#ee6d86", layout.Tint[3]);
        Assert.Null(layout.Tint[2]);
        ProjectDocument folded = Grouped(true);
        TrackLayout closed = TrackLayout.Of(folded);
        Assert.Equal([64, 0, 64, 0], closed.Heights);
        Assert.Equal(160, closed.Total);
        Assert.Equal(-1, closed.RowAt(64));
        Assert.Equal(2, closed.RowAt(96));
        Assert.Equal(2, closed.RowAt(180));
        ClipDrag drag = new(folded, ClipId.From("a"), TimelineGeometry.Default, closed, 1, 24);
        drag.Move(100, 75);
        Assert.Null(drag.Commit());
    }

    /// <summary>A fold elsewhere invalidates the pointer's captured rows, even if the lifted track is still visible.</summary>
    [Fact]
    public void ARemoteFoldInvalidatesTheCapturedDropTargets()
    {
        ProjectDocument song = Grouped(false);
        ClipDrag drag = new(song, ClipId.From("a"), TimelineGeometry.Default, TrackLayout.Of(song), 1, 24);
        drag.Move(100, 111);
        Assert.NotNull(drag.Commit());
        Assert.True(drag.MatchesRows(song, TrackLayout.Of(song)));
        ProjectDocument folded = Grouped(true);
        Assert.False(drag.MatchesRows(folded, TrackLayout.Of(folded)));
        ProjectDocument reordered = song with { Tracks = [.. song.Tracks.Reverse()] };
        Assert.False(drag.MatchesRows(reordered, TrackLayout.Of(reordered)));
    }

    /// <summary>Selection, arrow navigation, nudges and ranges cannot edit a clip hidden by a fold.</summary>
    [Fact]
    public void FoldingInvalidatesSelectionsAndKeyboardNavigationSkipsHiddenClips()
    {
        ProjectDocument song = Grouped(false);
        ProjectDocument folded = Grouped(true);
        ArrangementRange? before = ArrangementRange.Between(song, 0, 2, 0, 2);
        Assert.NotNull(before);
        Assert.Null(before.FirstRow(folded));
        Assert.Null(ArrangementRange.Between(folded, 0, 2, 0, 2));
        SessionSelection selection = new();
        selection.SelectClip(song.Tracks[1].Id, ClipId.From("b"));
        selection.Prune(folded);
        Assert.Null(selection.Clip);
        Assert.Null(selection.Track);
        Assert.Equal(ClipId.From("c"), ClipNavigator.Next(folded, ClipId.From("a"), "ArrowDown"));
        Assert.Equal(folded.Tracks[2].Id, ClipMoves.Nudge(folded, ClipId.From("a"), "ArrowDown")?.Track);
    }

    private static ProjectDocument Grouped(bool folded)
    {
        TrackGroup group = new()
        {
            Id = GroupId.From("band"),
            Name = "Band",
            Color = "#ee6d86",
            Collapsed = folded,
            Tint = true,
            Muted = false,
            Soloed = false,
            Volume = 1,
        };
        return Song.Empty().With(
            Song.NewTrack("first", 64, Song.Audio("a", 0, 1)),
            Song.NewTrack("second", 64, Song.Audio("b", 0, 1)) with { Group = group.Id },
            Song.NewTrack("third", 64, Song.Audio("c", 0, 1)),
            Song.NewTrack("fourth") with { Group = group.Id }) with
        { Groups = [group] };
    }
}
