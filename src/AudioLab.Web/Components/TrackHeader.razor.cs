using AudioLab.Core.Model;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Components;

/// <summary>The track header shows identity, toggles, source, volume, pan and a meter.</summary>
public sealed partial class TrackHeader
{
    private Track? _drawn;

    private bool _selected;

    private bool _editable;

    private bool _hasPan;

    private string? _reason;

    private double _height;

    private string? _color;

    private int _index = -1;

    /// <summary>The track.</summary>
    [Parameter, EditorRequired]
    public Track Track { get; set; } = null!;

    /// <summary>The track's place in the list, from 0.</summary>
    [Parameter]
    public int Index { get; set; }

    /// <summary>Whether the track is the selected one.</summary>
    [Parameter]
    public bool Selected { get; set; }

    /// <summary>The height of the row, from the document.</summary>
    [Parameter]
    public double Height { get; set; }

    /// <summary>The track colour as a style value, already mapped to the nearest track token.</summary>
    [Parameter, EditorRequired]
    public string ColorToken { get; set; } = string.Empty;

    /// <summary>Whether the toggles act; when not, they are disabled.</summary>
    [Parameter]
    public bool Editable { get; set; }

    /// <summary>Why the toggles do nothing now, for their titles; null when they act.</summary>
    [Parameter]
    public string? Reason { get; set; }

    /// <summary>Raised with the track when its mute toggle is pressed.</summary>
    [Parameter]
    public EventCallback<TrackId> OnMute { get; set; }

    /// <summary>Raised with the track when its solo toggle is pressed.</summary>
    [Parameter]
    public EventCallback<TrackId> OnSolo { get; set; }

    /// <summary>Receives a pan change on a full-height header, from -1 to 1.</summary>
    [Parameter]
    public EventCallback<(TrackId Track, double Pan)> OnPan { get; set; }

    /// <summary>Raised with the track when its name is double-clicked.</summary>
    [Parameter]
    public EventCallback<TrackId> OnRename { get; set; }

    /// <summary>Raised with the track when its header is pressed.</summary>
    [Parameter]
    public EventCallback<TrackId> OnSelect { get; set; }

    /// <summary>Opens the colour, height and icon settings for this track.</summary>
    [Parameter]
    public EventCallback<TrackId> OnAppearance { get; set; }

    private const string RecordingReason = "Recording and input monitoring arrive with the audio engine.";

    /// <summary>Starts a possible reorder on the track name. The arrangement menu offers keyboard moves.</summary>
    [Parameter]
    public EventCallback<(TrackId Track, double Y)> OnMove { get; set; }

    private string NameHint => $"Select {Track.Name}. Double-click to rename." +
        (Editable && OnMove.HasDelegate ? " Drag to reorder." : string.Empty);

    private Task BeginMove(Microsoft.AspNetCore.Components.Web.PointerEventArgs press) =>
        Editable && press.Button == 0 ? OnMove.InvokeAsync((Track.Id, press.ClientY)) : Task.CompletedTask;

    private string Number => TrackText.Number(Index);

    private string? Image => Track.Icon is { } icon && icon.StartsWith("data:", StringComparison.Ordinal)
        && TrackIcon.IsValid(icon) ? icon : null;

    private string Badge => Track.Icon is { Length: <= TrackIcon.MaxTextLength } icon && TrackIcon.IsValid(icon) ? icon : Number;

    private string Source => TrackText.Source(Track);

    private double VolumePosition => FaderScale.Position(Track.Volume);

    private string VolumeText => FaderScale.Text(Track.Volume);

    /// <inheritdoc />
    protected override bool ShouldRender()
    {
        bool changed = !ReferenceEquals(_drawn, Track) && !Equals(_drawn, Track);
        changed |= Editable != _editable || Reason != _reason || Selected != _selected;
        changed |= Height != _height || ColorToken != _color || Index != _index;
        changed |= _hasPan != OnPan.HasDelegate;
        _hasPan = OnPan.HasDelegate;
        _drawn = Track;
        _selected = Selected;
        _editable = Editable;
        _reason = Reason;
        _height = Height;
        _color = ColorToken;
        _index = Index;
        return changed;
    }

    private Task MuteAsync() => OnMute.InvokeAsync(Track.Id);

    private Task PanAsync(double pan) => OnPan.InvokeAsync((Track.Id, pan));

    private Task SoloAsync() => OnSolo.InvokeAsync(Track.Id);

    private Task RenameAsync() => OnRename.InvokeAsync(Track.Id);

    private Task SelectAsync()
    {
        return OnSelect.InvokeAsync(Track.Id);
    }
}
