using AudioLab.Core.Model;
using AudioLab.Web.Components;

namespace AudioLab.Web.Screens;

/// <summary>Instrumentals and effects retain independent descriptions and model options between mode changes.</summary>
public sealed partial class GeneratePanel
{
    private readonly SoundChoices _sounds = new();
    private string _mode = "speech";
    private string _music = string.Empty;
    private string _lyrics = string.Empty;
    private SoundSettings _song = new();
    private string _sound = string.Empty;
    private SoundSettings _instrumental = new();
    private SoundSettings _effect = new();
    private SoundSettings _pad = new("1");
    private bool _toPad;
    private SoundSettings _soundDraft = new();
    private bool _soundOpen;
    private double _maxSeconds;

    private bool Speech => _mode == "speech";
    private bool Music => _mode == "music";
    private bool Ready => Speech ? _voices.Count > 0 : _maxSeconds > 0 && _setup is null;
    private bool Pad => !Speech && !Music && _toPad;

    private bool Ace => _model == "acestep";
    private int StepLimit => GenerateSound.StepLimit(_model);
    private string GenerateLabel => Speech ? "Generate speech" : Ace && !string.IsNullOrWhiteSpace(_lyrics) ? "Generate song"
        : Music ? "Generate instrumental" : Pad ? "Generate pad" : "Generate sound";

    private void TogglePad() => _toPad = !_toPad;

    private void ChooseSound(string id)
    {
        if (_busy)
        {
            return;
        }
        _sounds.Choose(Music, id);
        _error = null;
        ReadSound();
    }

    private void ReadSound()
    {
        SoundInventory? sound = _sounds.Selected(Music);
        _model = sound?.Model ?? string.Empty;
        _maxSeconds = sound?.MaxSeconds ?? 0;
        _setup = sound is null ? "No sound engines available." : sound.Setup;
    }

    private IReadOnlyList<SegmentItem> Modes =>
    [
        new("music", "Music", Label: "Music", Reason: _status),
        new("speech", "Speech", Label: "Speech", Reason: _status),
        new("sound", "Sound", Label: "Sound", Reason: _status),
    ];

    private string Description
    {
        get => Music ? _music : _sound;
        set
        {
            if (Music)
            {
                _music = value;
            }
            else
            {
                _sound = value;
            }
        }
    }

    private SoundSettings Settings
    {
        get => Ace ? _song : Music ? _instrumental : Pad ? _pad : _effect;
        set
        {
            if (Ace)
            {
                _song = value;
            }
            else if (Music)
            {
                _instrumental = value;
            }
            else if (Pad)
            {
                _pad = value;
            }
            else
            {
                _effect = value;
            }
        }
    }

    private Task SelectAsync(string mode)
    {
        if (_busy || mode == _mode)
        {
            return Task.CompletedTask;
        }
        _mode = mode;
        return RefreshAsync();
    }

    private void OpenSound()
    {
        _soundDraft = Settings;
        _soundOpen = true;
    }

    private void SetSoundOpen(bool open) => _soundOpen = open;

    private void SetSeconds(string seconds) => _soundDraft = _soundDraft with { Seconds = seconds };

    private void SetSteps(string steps) => _soundDraft = _soundDraft with { Steps = steps };

    private void SetSeed(string seed) => _soundDraft = _soundDraft with { Seed = seed };

    private void ToggleTempo() => Settings = Settings with { Tempo = !Settings.Tempo };

    private void ApplySound()
    {
        if (_soundDraft.Error(_maxSeconds, StepLimit) is null)
        {
            Settings = _soundDraft;
            _soundOpen = false;
        }
    }

    private GenerateSound SoundRequest(double start) =>
        Settings.Request(_model, Description, Music ? AudioLab.Core.Rules.TempoMap.From(Document).BpmAt(start) : null,
            Document.TimeSignature.Numerator, _lyrics);
}
