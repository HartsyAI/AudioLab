using AudioLab.Core.Model;

namespace AudioLab.Web.Session;

/// <summary>Where each track's row starts and how tall it is, from the document's heights; the headers and the lanes read the same rows.</summary>
/// <remarks>A row is its clip lane, then its automation lane when the track shows one (D70). The clip lane is <see cref="ClipHeights"/>.</remarks>
public sealed class TrackLayout
{
    /// <summary>The least a row is drawn, so a hand-edited file cannot make a header unusable.</summary>
    public const double MinimumHeight = 16;

    /// <summary>The height of an automation lane in pixels; the same value as <c>--automation-height</c> in tokens.css.</summary>
    public const double AutomationHeight = 40;

    /// <summary>One compact row above the first member of each group, including a folded group.</summary>
    public const double GroupHeight = 32;

    private TrackLayout(double[] tops, double[] clipHeights, double[] heights, double total, TrackGroup?[] headers, string?[] tint)
    {
        Tint = tint;
        Headers = headers;
        Tops = tops;
        ClipHeights = clipHeights;
        Heights = heights;
        Total = total;
    }

    /// <summary>The top of each track's row, in track order.</summary>
    public IReadOnlyList<double> Tops { get; }

    /// <summary>The height of each track's clip lane.</summary>
    public IReadOnlyList<double> ClipHeights { get; }

    /// <summary>The height of each whole row: the clip lane and the automation lane when it is shown.</summary>
    public IReadOnlyList<double> Heights { get; }

    /// <summary>The group header before each track, or null if there is none.</summary>
    public IReadOnlyList<TrackGroup?> Headers { get; }

    /// <summary>The group's tint on clips without their own colour.</summary>
    public IReadOnlyList<string?> Tint { get; }

    /// <summary>Whether a track is hidden by its group's fold.</summary>
    public static bool Hidden(ProjectDocument document, Track track)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(track);
        return track.Group is { } id && document.Groups.Any(group => group.Id == id && group.Collapsed);
    }

    /// <summary>The height of all the rows.</summary>
    public double Total { get; }

    /// <summary>The rows of a document's tracks.</summary>
    public static TrackLayout Of(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        int count = document.Tracks.Count;
        double[] clipHeights = new double[count];
        double[] heights = new double[count];
        double[] tops = new double[count];
        TrackGroup?[] headers = new TrackGroup?[count];
        string?[] tint = new string?[count];
        Dictionary<GroupId, TrackGroup> groups = document.Groups.ToDictionary(group => group.Id);
        HashSet<GroupId> shown = [];
        double top = 0;
        for (int i = 0; i < count; i++)
        {
            if (document.Tracks[i].Group is { } id && groups.TryGetValue(id, out TrackGroup? group))
            {
                tint[i] = group.Tint ? group.Color : null;
                if (shown.Add(id))
                {
                    headers[i] = group;
                    top += GroupHeight;
                }
                if (group.Collapsed)
                {
                    tops[i] = top;
                    continue;
                }
            }
            TrackView view = document.Tracks[i].View;
            clipHeights[i] = Math.Max(MinimumHeight, view.Height);
            heights[i] = clipHeights[i] + (view.AutomationVisible ? AutomationHeight : 0);
            tops[i] = top;
            top += heights[i];
        }
        return new TrackLayout(tops, clipHeights, heights, top, headers, tint);
    }

    /// <summary>The top of a row's automation lane, in lane pixels; the row's own top when it shows none.</summary>
    public double AutomationTop(int row) => Tops[row] + ClipHeights[row];

    /// <summary>The visible track at a point. Group headings have no target. Past the end, use the last visible track.</summary>
    public int RowAt(double y)
    {
        int last = -1;
        for (int row = 0; row < Tops.Count; row++)
        {
            if (Headers[row] is not null && y < Tops[row])
            {
                return -1;
            }
            if (Heights[row] == 0)
            {
                continue;
            }
            last = row;
            if (y < Tops[row] + Heights[row])
            {
                return row;
            }
        }
        return last;
    }
}
