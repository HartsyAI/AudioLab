using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>The current and upcoming lyric lines. Seeking and following the transport leave the document alone.</summary>
public sealed partial class LyricStrip : IDisposable
{
    private LyricTimeline.Line? _current;
    private LyricTimeline.Line? _next;
    private double _time;

    /// <summary>The arrangement's audible lines.</summary>
    [Parameter, EditorRequired]
    public LyricTimeline Timeline { get; set; } = null!;

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    /// <inheritdoc />
    protected override void OnInitialized() => Playback.Changed += Follow;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        _time = Playback.Position;
        (_current, _next) = Timeline.At(_time);
    }

    /// <inheritdoc />
    public void Dispose() => Playback.Changed -= Follow;

    private void Follow()
    {
        double time = Playback.Position;
        if (_time == time)
        {
            return;
        }
        (LyricTimeline.Line? current, LyricTimeline.Line? next) = Timeline.At(time);
        _time = time;
        if (current is null && _current is null && ReferenceEquals(next, _next))
        {
            return;
        }
        (_current, _next) = (current, next);
        _ = InvokeAsync(StateHasChanged);
    }

    private static string SeekName(LyricWord word) => $"Seek to {word.Word} at {TimeText.Counter(word.Start)}";

    private ButtonVariant Look(LyricWord word) => _time >= word.Start && _time < word.End ? ButtonVariant.Primary : ButtonVariant.Default;

    private string Fill(LyricWord word)
    {
        double length = word.End - word.Start;
        double part = length > 0 ? Math.Clamp((_time - word.Start) / length, 0, 1) : _time >= word.Start ? 1 : 0;
        return FormattableString.Invariant($"{part * 100:0.#}%");
    }

    // A transcript or imported file can put an entire verse on one line. Keep the visible controls bounded.
    private IEnumerable<LyricWord> Window(LyricTimeline.Line line)
    {
        int count = Math.Min(LyricsRules.LineWords, line.Words.Length);
        int index = LyricsTiming.LastStarted(line.Words, _time) ?? 0;
        int first = Math.Clamp(index - count / 2, 0, line.Words.Length - count);
        return line.Words.Skip(first).Take(count);
    }
}
