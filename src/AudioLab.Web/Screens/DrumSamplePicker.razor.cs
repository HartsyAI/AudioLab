using AudioLab.Core.Model;
using AudioLab.Web.Media;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Assigns a library file to a drum lane with one undoable change.</summary>
public sealed partial class DrumSamplePicker
{
    private BeatLaneId? _opened;
    private MediaId? _original;
    private string? _chosen;
    private int _shown;
    private string _search = string.Empty;
    private bool _busy;
    private string? _error;

    /// <summary>The target lane while the picker is open.</summary>
    [Parameter]
    public BeatLane? Lane { get; set; }

    /// <summary>Session actions and edit permission.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    /// <summary>Files in the current user's library.</summary>
    [Parameter, EditorRequired]
    public MediaLibrary Library { get; set; } = null!;

    /// <summary>Dismisses the picker.</summary>
    [Parameter]
    public EventCallback Close { get; set; }

    /// <summary>Restores focus when the dialog has closed.</summary>
    [Parameter]
    public EventCallback OnClosed { get; set; }

    private string Description => $"Select audio for {Lane?.Name}. The pattern and gain stay the same.";

    private string? Waiting => _busy ? "Waiting for the server." : null;

    private string Selected => _chosen is null ? "No sample" : Library.Find(_chosen)?.Name ?? "File unavailable";

    private IEnumerable<MediaSummary> Matches => Library.Files.Where(file => file.Name.Contains(_search, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<MediaSummary> Files => Matches.Take(_shown);

    private bool More => Matches.Skip(_shown).Any();

    private string? Block => Waiting ?? (!Actions.CanEdit ? Actions.Reason ?? "Editing is unavailable."
        : Lane?.Media != _original ? "The sample changed. Reopen this picker."
        : _chosen == _original?.Value ? "Choose a different sample."
        : _chosen is not null && Library.Find(_chosen) is null ? "This file is no longer available."
        : null);

    private static string FileName(MediaSummary file) => $"{file.Name}, {TimeText.Counter(file.Duration)}";

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (_opened != Lane?.Id)
        {
            _opened = Lane?.Id;
            _original = Lane?.Media;
            _chosen = _original?.Value;
            _error = null;
            Search(string.Empty);
        }
    }

    private void Search(string value)
    {
        _search = value;
        _shown = MediaListView.PageSize;
    }

    private void ShowMore() => _shown += MediaListView.PageSize;

    internal void Pick(string? file)
    {
        _chosen = file;
        _error = null;
    }

    private Task CancelAsync(bool open) => open ? Task.CompletedTask : Close.InvokeAsync();

    internal async Task ApplyAsync()
    {
        if (Lane is not { } lane || Block is not null)
        {
            return;
        }
        _busy = true;
        try
        {
            EditResult result = await Actions.Beats.SetLaneMedia(lane.Id, _chosen is null ? null : MediaId.From(_chosen));
            if (_opened == lane.Id && result.Succeeded)
            {
                await Close.InvokeAsync();
            }
            else if (_opened == lane.Id)
            {
                _error = result.Refusal;
            }
        }
        finally
        {
            _busy = false;
        }
    }
}
