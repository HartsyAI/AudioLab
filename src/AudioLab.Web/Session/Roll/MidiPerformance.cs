using AudioLab.Core.Api;
using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Web.Session.Roll;

/// <summary>Notes and sustain captured from one input, timed against the audible playhead.</summary>
public sealed class MidiPerformance(double start)
{
    private readonly List<ImportedNote> _notes = [];
    private readonly List<ImportedControlChange> _pedal = [];
    private readonly Dictionary<(int Channel, int Pitch), int> _held = [];
    private readonly HashSet<int> _sustained = [];
    private double _last;

    /// <summary>Whether the take exceeds the project limits and must be refused in full.</summary>
    public bool Overflow { get; private set; }

    /// <summary>Accepts a short MIDI message at its latency-corrected project time in seconds.</summary>
    public void Receive(double position, int status, int pitch, int value)
    {
        if (Overflow || !double.IsFinite(position) || status is < 128 or > 255 || pitch is < 0 or > 127 || value is < 0 or > 127)
        {
            return;
        }
        _last = Math.Max(_last, position - start);
        int channel = status & 15;
        switch (status & 240)
        {
            case 128:
            case 144:
                Release(channel, pitch);
                if (status >= 144 && value > 0)
                {
                    if (_notes.Count >= ProjectLimits.MaxListItems)
                    {
                        Overflow = true;
                        return;
                    }
                    _held[(channel, pitch)] = _notes.Count;
                    _notes.Add(new ImportedNote(pitch, _last, NoteRules.MinDuration, value));
                }
                break;
            case 176 when pitch == 64:
                Pedal(channel, value);
                break;
            case 176 when pitch is 120 or 123:
                ReleaseHeld(channel);
                if (pitch == 120)
                {
                    Pedal(channel, 0);
                }
                break;
            case 176 when pitch == 121:
                Pedal(channel, 0);
                break;
            case 240 when status == 255:
                ReleaseHeld(null);
                _sustained.Clear();
                WritePedal(0);
                break;
        }
    }

    /// <summary>Closes held notes and rounds the take up to whole bars from its start, using the project's tempo map.</summary>
    public MidiTake? Finish(ProjectDocument document, double position)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_notes.Count == 0 || Overflow)
        {
            return null;
        }
        _last = Math.Max(_last, position - start);
        ReleaseHeld(null);
        WritePedal(0);
        double end = Math.Max(_last, _notes.Max(note => note.Start + note.Duration));
        TempoMap tempo = TempoMap.From(document);
        double beats = tempo.BeatsAt(start + end) - tempo.BeatsAt(start);
        double bars = Math.Max(1, Math.Ceiling((beats - ProjectLimits.Tolerance) / MeterRules.BeatsPerBar(document.TimeSignature)));
        double length = Math.Max(Math.Max(MidiClip.MinLength, end), tempo.BarsFrom(start, bars, document.TimeSignature));
        return Overflow ? null : new MidiTake(start, length, _notes, _pedal);
    }

    private void Release(int channel, int pitch)
    {
        if (_held.Remove((channel, pitch), out int index))
        {
            ImportedNote note = _notes[index];
            _notes[index] = note with { Duration = Math.Max(NoteRules.MinDuration, _last - note.Start) };
        }
    }

    private void ReleaseHeld(int? channel)
    {
        foreach ((int source, int pitch) in _held.Keys.ToArray())
        {
            if (channel is null || source == channel)
            {
                Release(source, pitch);
            }
        }
    }

    private void Pedal(int channel, int value)
    {
        if (value >= 64)
        {
            _sustained.Add(channel);
        }
        else
        {
            _sustained.Remove(channel);
        }
        WritePedal(_sustained.Count > 0 ? 127 : 0);
    }

    private void WritePedal(int value)
    {
        if ((_pedal.Count > 0 ? _pedal[^1].Value : 0) == value)
        {
            return;
        }
        if (_pedal.Count > 0 && _last == _pedal[^1].Time)
        {
            _pedal.RemoveAt(_pedal.Count - 1);
        }
        else if (_pedal.Count >= ProjectLimits.MaxListItems)
        {
            Overflow = true;
        }
        else
        {
            _pedal.Add(new ImportedControlChange(_last, 64, value));
        }
    }
}
