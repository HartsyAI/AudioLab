using AudioLab.Core.Model;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Edits a score attached to the selected audio clip. Local drafts never follow the selection onto a different clip.</summary>
public sealed partial class ScorePanel : IDisposable
{
    private ClipId? _clip;
    private ScoreMeta? _saved;
    private string _abc = string.Empty;
    private string _label = string.Empty;
    private string? _message;
    private bool _confirm;
    private bool _busy;
    private int _selection;

    /// <summary>The live project revision.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>Commands and connection state.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    [Inject]
    private SessionSelection Selection { get; set; } = default!;

    private AudioClip? Selected => Selection.Clip is { } id ? LyricsTiming.Find(Document, id)?.Clip : null;

    private bool Dirty => _abc != (_saved?.Abc ?? string.Empty) || _label != (_saved?.Label ?? string.Empty);

    private bool Conflict => _saved != Selected?.Meta?.Score;

    private string? BusyReason => _busy ? "Waiting for the server." : null;

    private string? Block => !Actions.CanEdit ? Actions.Reason ?? "Not connected." : Conflict
        ? "The score changed elsewhere. Copy any edits you want to keep, then discard edits to reload it." : BusyReason;

    private string? SaveBlock => Block ?? (!Dirty ? "No unsaved changes." : string.IsNullOrWhiteSpace(_abc) ? "Enter an ABC score first." : null);

    private string? ClearBlock => Block ?? (Dirty ? "Save or discard edits before removing the score." : null);

    private string Status => Conflict ? Block! : _message ?? (Dirty ? "Unsaved changes. Save before switching clips or tabs."
        : _saved is null ? "No score attached." : "Score saved.");

    /// <inheritdoc />
    protected override void OnInitialized() => Selection.Changed += Refresh;

    /// <inheritdoc />
    protected override void OnParametersSet() => Follow();

    /// <inheritdoc />
    public void Dispose() => Selection.Changed -= Refresh;

    private void Refresh() => _ = InvokeAsync(() =>
    {
        Follow();
        StateHasChanged();
    });

    private void Follow()
    {
        AudioClip? clip = Selected;
        if (_clip != clip?.Id)
        {
            _selection++;
            _busy = false;
            _clip = clip?.Id;
            Reload();
        }
        else if (_saved != clip?.Meta?.Score && (!Dirty || MatchesDraft(clip?.Meta?.Score)))
        {
            Reload();
        }
    }

    private bool MatchesDraft(ScoreMeta? score) => _abc == (score?.Abc ?? string.Empty) && _label == (score?.Label ?? string.Empty);

    private void Reload()
    {
        _saved = Selected?.Meta?.Score;
        _abc = _saved?.Abc ?? string.Empty;
        _label = _saved?.Label ?? string.Empty;
        _message = null;
        _confirm = false;
    }

    private void EditText(string text)
    {
        _abc = text;
        _message = null;
    }

    private void EditLabel(string label)
    {
        _label = label;
        _message = null;
    }

    private string Download(ClipId id) => $"api/projects/{Document.Id.Value}/clips/{id.Value}/score.abc";

    private void ConfirmClear() => _confirm = ClearBlock is null;

    private void SetConfirm(bool open) => _confirm = open;

    private Task SaveAsync() => CommitAsync(false);

    private Task ClearAsync() => CommitAsync(true);

    private async Task CommitAsync(bool clear)
    {
        if (Selected is not { } clip || (clear ? !_confirm || ClearBlock is not null : SaveBlock is not null))
        {
            return;
        }
        _confirm = false;
        _busy = true;
        int selection = _selection;
        EditResult result = clear ? await Actions.Score.Clear(clip.Id) : await Actions.Score.Save(clip, _abc, _label);
        if (_selection == selection)
        {
            _busy = false;
            Follow();
            _message = result.Refusal;
        }
    }
}
