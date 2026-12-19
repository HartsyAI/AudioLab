using System.Globalization;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Edits one selected clip. A new selection gets a fresh inspector, including its dialog and gain drag.</summary>
public sealed partial class ClipInspector
{
    private bool _busy;
    private bool _open;
    private Property? _property;
    private string? _error;
    private string _text = string.Empty;

    /// <summary>The selected audio clip, absent for MIDI.</summary>
    [Parameter]
    public AudioClip? Audio { get; set; }

    /// <summary>The tempo at the start of the selected audio.</summary>
    [Parameter]
    public double TargetBpm { get; set; }

    /// <summary>The selected MIDI clip, absent for audio.</summary>
    [Parameter]
    public MidiClip? Midi { get; set; }

    /// <summary>The track that owns the selection.</summary>
    [Parameter, EditorRequired]
    public Track Track { get; set; } = null!;

    /// <summary>Live commands and edit permissions.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    [Inject]
    private TrackColorMap Colors { get; set; } = default!;

    private ClipId Id => Audio?.Id ?? Midi!.Id;

    private string Name => Audio?.Name ?? Midi!.Name;

    private string? Color => Audio?.Color ?? Midi?.Color;

    private bool Muted => Audio?.Muted ?? Midi!.Muted;

    private int? Swatch => Color is null ? null : Colors.Nearest(Color) - 1;

    private double Start => Audio?.Start ?? Midi!.Start;

    private double Duration => Audio is null ? Midi!.Length : ClipRules.VisibleLength(Audio);

    private bool Blocked => _busy || !Actions.CanEdit;

    private string? Reason => _busy ? "Waiting for the project." : Actions.Reason;

    private string? InheritReason => Reason ?? (Color is null ? "This clip already follows its track." : null);

    private static string Seconds(double value) => value.ToString("0.###", CultureInfo.InvariantCulture) + " s";

    // A square taper covers the full linear range while keeping small gains easy to set.
    private static double Position(double gain) => 2 * Math.Sqrt(gain / ProjectLimits.MaxGain) - 1;

    private static double Gain(double position) => Math.Pow((position + 1) / 2, 2) * ProjectLimits.MaxGain;

    private double GainPosition => Position(Audio!.Gain);

    private static double DefaultGainPosition => Position(1);

    private static string FormatGain(double position) => FaderScale.Readout(Gain(position));

    private Task GainAsync(double position) => SendAsync(() => Actions.Clips.Gain(Id, Gain(position)));

    private Task MuteAsync() => SendAsync(() => Actions.Clips.Mute(Id, !Muted));

    private Task LayerAsync(ClipLayer layer) => SendAsync(() => Actions.Clips.Layer(Id, layer));

    private Task ColorAsync(int index) => SendAsync(() => Actions.Clips.Color(Id, Colors.Values[index]));

    private Task InheritAsync() => SendAsync(() => Actions.Clips.Color(Id, null));

    private string Title => _property switch
    {
        Property.Name => "Rename clip",
        Property.Start => "Spot clip to time",
        Property.Length => "Set MIDI length",
        Property.TrimStart => "Trim start",
        Property.TrimEnd => "Trim end",
        Property.FadeIn => "Fade in",
        Property.FadeOut => "Fade out",
        _ => string.Empty,
    };

    private string FieldLabel => _property switch
    {
        Property.Name => "Clip name",
        Property.Length or Property.FadeIn or Property.FadeOut => "Duration in seconds",
        _ => "Timeline position in seconds",
    };

    private void Begin(Property property)
    {
        if (Blocked || _open)
        {
            return;
        }
        _property = property;
        _error = null;
        _open = true;
        double value = property switch
        {
            Property.TrimEnd => ClipRules.EndOf(Audio!),
            Property.FadeIn => Audio!.FadeIn,
            Property.FadeOut => Audio!.FadeOut,
            Property.Length => Duration,
            _ => Start,
        };
        _text = property == Property.Name ? Name : value.ToString("R", CultureInfo.InvariantCulture);
    }

    private void Closed()
    {
        _property = null;
        _error = null;
    }

    private Task ConfirmAsync()
    {
        if (!_open || Blocked)
        {
            return Task.CompletedTask;
        }
        if (_property == Property.Name)
        {
            return SendAsync(() => Actions.Clips.Rename(Id, _text.Trim()));
        }
        if (!double.TryParse(_text, NumberStyles.Float, CultureInfo.InvariantCulture, out double time) || !double.IsFinite(time) || time < 0)
        {
            _error = "Enter a time of zero seconds or more.";
            return Task.CompletedTask;
        }
        return SendAsync(() => _property switch
        {
            Property.Start => Actions.Clips.Spot(Id, time),
            Property.Length => Actions.Clips.Length(Id, time),
            Property.TrimStart => Actions.Clips.Trim(Id, ClipEdge.Start, time),
            Property.TrimEnd => Actions.Clips.Trim(Id, ClipEdge.End, time),
            Property.FadeIn => Actions.Clips.Fade(Id, ClipEdge.Start, time),
            Property.FadeOut => Actions.Clips.Fade(Id, ClipEdge.End, time),
            _ => throw new InvalidOperationException(),
        });
    }

    private async Task SendAsync(Func<Task<EditResult>> send)
    {
        if (Blocked)
        {
            return;
        }
        _busy = true;
        try
        {
            EditResult result = await send();
            _error = result.Refusal;
            if (result.Succeeded)
            {
                _open = false;
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private enum Property
    {
        Name,
        Start,
        Length,
        TrimStart,
        TrimEnd,
        FadeIn,
        FadeOut,
    }
}
