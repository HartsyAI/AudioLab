using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Interop;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>The section and group menu of the arrangement's corner: it acts on the section under the playhead and on the selected track.</summary>
/// <remarks>Each command is one edit, so one undo step; a rename asks for the name in a dialog first.</remarks>
public sealed partial class ArrangementMenu : IDisposable
{
    /// <summary>The id of the menu's wrapper, so that its shortcut can move the focus to its button.</summary>
    public const string MenuId = "arrangement-menu";

    // A move into a group is a choice among the project's groups: its item id carries the group, and it has no shortcut of its own.
    private const string MovePrefix = "group.move:";

    // The menu is the behaviour library's, whose parts need the browser's script runtime; elsewhere the commands are reached by their keys.
    private static bool InBrowser => OperatingSystem.IsBrowser();

    private Func<KeyChord, bool>? _handler;

    private SectionId? _shownSection;

    private AudioClip? _selectedAudio;

    private bool _canSplit;

    private SectionId? _renamingSection;

    private GroupId? _renamingGroup;

    private string _nameDraft = string.Empty;

    private string? _renameError;

    // A second press while an add or a rename is on its way would send a second command.
    private bool _busy;

    private TrackId? _removing;

    private string? _removeError;

    /// <summary>The document.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>What the screen can do to the project; when it cannot edit, every command is disabled.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    /// <summary>Opens the tempo change dialog at the playhead.</summary>
    [Parameter]
    public EventCallback<double> OnAddTempo { get; set; }

    [Inject]
    private SessionSelection Selection { get; set; } = default!;

    [Inject]
    private ClipDragState Drags { get; set; } = default!;

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    [Inject]
    private IElementFocus Focus { get; set; } = default!;

    [Inject]
    private ArrangementKeys Keys { get; set; } = default!;

    /// <summary>The section under the playhead, which the section commands act on; null between sections.</summary>
    internal Section? CurrentSection => SectionRules.At(Document.Sections, Playback.Position);

    /// <summary>The selected track, which the group commands act on.</summary>
    internal Track? SelectedTrack => Selection.Track is { } id ? Document.Tracks.FirstOrDefault(track => track.Id == id) : null;

    /// <summary>The group of the selected track, or null.</summary>
    internal TrackGroup? SelectedGroup => SelectedTrack is { } track ? GroupRules.GroupOf(track, Document.Groups) : null;

    /// <summary>Whether the rename dialog is open.</summary>
    internal bool Renaming => _renamingSection is not null || _renamingGroup is not null;

    /// <summary>The name typed in the rename dialog.</summary>
    internal string NameDraft => _nameDraft;

    /// <summary>The refusal the rename dialog shows, or null.</summary>
    internal string? RenameError => _renameError;

    /// <summary>The menu's items: commands with their shortcuts, then a move into each other group, then the destructive commands.</summary>
    internal IReadOnlyList<MenuItem> Items
    {
        get
        {
            bool off = !Actions.CanEdit;
            Section? section = CurrentSection;
            Track? track = SelectedTrack;
            TrackGroup? group = SelectedGroup;
            bool clipOff = off || _busy || Drags.Current is not null || SelectedClip is null;
            List<MenuItem> items =
            [
                Item(Shortcuts.ClipSplit, Shortcuts.ClipSplit.Name, clipOff || !CanSplit(Playback.Position)),
                Item(Shortcuts.ClipDuplicate, Shortcuts.ClipDuplicate.Name, clipOff),
                Item(Shortcuts.TrackUp, Shortcuts.TrackUp.Name, !CanMove(track, MoveDirection.Up)),
                Item(Shortcuts.TrackDown, Shortcuts.TrackDown.Name, !CanMove(track, MoveDirection.Down)),
                Item(Shortcuts.TrackDuplicate, Shortcuts.TrackDuplicate.Name, off || _busy || track is null),
                new("tempo.add", "Add tempo change…", string.Empty, Disabled: off || _busy || !OnAddTempo.HasDelegate),
                Item(Shortcuts.SectionAdd, Shortcuts.SectionAdd.Name, off || _busy || section is not null),
                Item(Shortcuts.SectionRename, section is null ? "Rename section" : $"Rename section {section.Name}", off || section is null),
                new(EditSection, "Section timing and colour…", string.Empty, Disabled: off || _busy || section is null),
                new(BuildSections, "Sections from markers…", string.Empty, Disabled: off || _busy || Document.Markers.Count == 0),
                new(NameClips, "Name clips after sections…", string.Empty, Disabled: off || _busy || Document.Sections.Count == 0),
                Item(Shortcuts.GroupCreate, track is null ? "New group from track" : $"New group from {track.Name}", off || _busy || track is null),
                Item(Shortcuts.GroupRename, group is null ? "Rename group" : $"Rename group {group.Name}", off || group is null),
                Item(Shortcuts.GroupUp, Shortcuts.GroupUp.Name, !CanMoveGroup(group, MoveDirection.Up)),
                Item(Shortcuts.GroupDown, Shortcuts.GroupDown.Name, !CanMoveGroup(group, MoveDirection.Down)),
                Item(
                    Shortcuts.GroupLeave,
                    track is not null && group is not null ? $"Take {track.Name} out of {group.Name}" : "Take track out of group",
                    off || group is null),
            ];
            if (track is not null)
            {
                foreach (TrackGroup other in Document.Groups.Where(candidate => candidate.Id != group?.Id))
                {
                    items.Add(new MenuItem(MovePrefix + other.Id.Value, $"Move {track.Name} into {other.Name}", string.Empty, Disabled: off));
                }
            }
            items.Add(Item(Shortcuts.ClipDelete, Shortcuts.ClipDelete.Name, clipOff, true));
            items.Add(Item(Shortcuts.SectionDelete, section is null ? "Delete section" : $"Delete section {section.Name}", off || section is null, true));
            items.Add(Item(Shortcuts.GroupUngroup, group is null ? "Ungroup" : $"Ungroup {group.Name}", off || group is null, true));
            items.Add(Item(Shortcuts.TrackRemove, "Remove track", off || _busy || track is null, true));
            return items;
        }
    }

    private bool CanMove(Track? track, MoveDirection direction) => Actions.CanEdit && !_busy && track is not null
        && GroupRules.MoveTrack(Document.Tracks, track.Id, direction) is not null;

    private bool CanMoveGroup(TrackGroup? group, MoveDirection direction) => Actions.CanEdit && !_busy && group is not null
        && GroupRules.MoveGroup(Document.Tracks, group.Id, direction) is not null;

    internal bool Removing => _removing is not null;

    private ClipId? SelectedClip => Selection.Clip is { } clip && SelectedTrack is { } track
        && (_selectedAudio?.Id == clip || track.MidiClips.Any(midi => midi.Id == clip)) ? clip : null;

    private bool CanSplit(double at) => _selectedAudio is { } audio && ClipRules.CanSplit(audio, at);

    private Track? RemovalTarget => _removing is { } id ? Document.Tracks.FirstOrDefault(track => track.Id == id) : null;

    private string? RemovalError => !Actions.CanEdit ? Actions.Reason : _removeError;

    private string RemovalText => RemovalTarget switch
    {
        { Kind: TrackKind.Bus } bus => $"Remove {bus.Name} and all sends to this bus? You can undo this.",
        { } track => $"Remove {track.Name} and all its clips? Media files stay in the library. You can undo this.",
        _ => "This track has already been removed.",
    };

    private string RenameTitle => _renamingGroup is not null ? "Rename group" : "Rename section";

    private string? RenameBlock => string.IsNullOrWhiteSpace(_nameDraft) ? "Enter a name." : null;

    /// <inheritdoc />
    public void Dispose()
    {
        Selection.Changed -= OnSelectionChanged;
        Playback.Changed -= OnPlaybackChanged;
        if (ReferenceEquals(Keys.Handler, _handler))
        {
            Keys.Handler = null;
        }
    }

    /// <summary>Runs the command of a key chord when it is one of the menu's and can run now; true when the chord was taken.</summary>
    internal bool Handle(KeyChord chord)
    {
        if (Shortcuts.ArrangementMenu.Matches(chord))
        {
            Focus.FocusIn(MenuId, "button");
            return true;
        }
        Shortcut? hit = Shortcuts.Arrangement.FirstOrDefault(shortcut => shortcut.Matches(chord));
        if (hit is null || Items.FirstOrDefault(item => item.Id == hit.Id) is not { Disabled: false })
        {
            return false;
        }
        // A key held down is one press: its repeats are taken and do nothing, so holding S adds one section.
        if (!chord.Repeat)
        {
            _ = InvokeAsync(async () =>
            {
                await RunAsync(hit.Id);
                StateHasChanged();
            });
        }
        return true;
    }

    /// <summary>Runs the command a menu item names.</summary>
    internal Task ChooseAsync(MenuItem item) => RunAsync(item.Id);

    /// <summary>Runs a command by its id: one edit, or opening the rename dialog.</summary>
    internal async Task RunAsync(string id)
    {
        if (!Actions.CanEdit)
        {
            return;
        }
        if (id is EditSection or BuildSections or NameClips)
        {
            BeginSectionTool(id);
            return;
        }
        if (id == Shortcuts.ClipSplit.Id || id == Shortcuts.ClipDuplicate.Id || id == Shortcuts.ClipDelete.Id)
        {
            await EditClipAsync(id);
            return;
        }
        if (id == "tempo.add")
        {
            await OnAddTempo.InvokeAsync(Playback.Position);
            return;
        }
        if (id == Shortcuts.TrackDuplicate.Id && SelectedTrack is { } original)
        {
            await OnceAsync(async () =>
            {
                EditResult result = await Actions.DuplicateTrack(original.Id);
                if (result.Succeeded && result.Created.Count > 0 && Selection.Track == original.Id)
                {
                    Selection.SelectTrack(TrackId.From(result.Created[0]));
                }
                return result;
            });
            return;
        }
        if (id == Shortcuts.TrackRemove.Id && SelectedTrack is { } target && !_busy)
        {
            _removing = target.Id;
            _removeError = null;
            return;
        }
        if (id == Shortcuts.TrackUp.Id || id == Shortcuts.TrackDown.Id)
        {
            MoveDirection direction = id == Shortcuts.TrackUp.Id ? MoveDirection.Up : MoveDirection.Down;
            if (SelectedTrack is { } moving && CanMove(moving, direction))
            {
                await OnceAsync(() => Actions.MoveTrack(moving.Id, direction));
            }
            return;
        }
        if (id == Shortcuts.GroupUp.Id || id == Shortcuts.GroupDown.Id)
        {
            MoveDirection direction = id == Shortcuts.GroupUp.Id ? MoveDirection.Up : MoveDirection.Down;
            if (SelectedGroup is { } movingGroup && CanMoveGroup(movingGroup, direction))
            {
                await OnceAsync(() => Actions.Groups.Move(movingGroup.Id, direction));
            }
            return;
        }
        if (id.StartsWith(MovePrefix, StringComparison.Ordinal))
        {
            if (SelectedTrack is { } track)
            {
                await Actions.Groups.Assign([track.Id], GroupId.From(id[MovePrefix.Length..]));
            }
            return;
        }
        if (id == Shortcuts.SectionAdd.Id)
        {
            await AddSectionAsync();
        }
        else if (id == Shortcuts.SectionRename.Id && CurrentSection is { } renamed)
        {
            BeginRename(renamed.Name, renamed.Id, null);
        }
        else if (id == Shortcuts.SectionDelete.Id && CurrentSection is { } removed)
        {
            await Actions.Sections.Remove(removed.Id);
        }
        else if (id == Shortcuts.GroupCreate.Id && SelectedTrack is { } grouped)
        {
            await OnceAsync(() => Actions.Groups.Create([grouped.Id]));
        }
        else if (id == Shortcuts.GroupRename.Id && SelectedGroup is { } named)
        {
            BeginRename(named.Name, null, named.Id);
        }
        else if (id == Shortcuts.GroupLeave.Id && SelectedTrack is { } leaving && SelectedGroup is not null)
        {
            await Actions.Groups.Assign([leaving.Id], null);
        }
        else if (id == Shortcuts.GroupUngroup.Id && SelectedGroup is { } dissolved)
        {
            await Actions.Groups.Ungroup(dissolved.Id);
        }
    }

    /// <summary>Sends the name typed in the dialog; an unchanged name sends nothing and closes it, a refusal stays in it.</summary>
    internal async Task RenameAsync()
    {
        if (_busy || RenameBlock is not null || !Renaming)
        {
            return;
        }
        string name = _nameDraft.Trim();
        string? current = _renamingSection is { } section
            ? Document.Sections.FirstOrDefault(candidate => candidate.Id == section)?.Name
            : Document.Groups.FirstOrDefault(candidate => candidate.Id == _renamingGroup)?.Name;
        if (current == name)
        {
            CloseRename();
            return;
        }
        _busy = true;
        EditResult result;
        try
        {
            result = _renamingSection is { } renamed
                ? await Actions.Sections.Rename(renamed, name)
                : await Actions.Groups.Rename(_renamingGroup!.Value, name);
        }
        finally
        {
            _busy = false;
        }
        if (result.Succeeded)
        {
            CloseRename();
        }
        else
        {
            _renameError = result.Refusal;
        }
    }

    /// <summary>Takes what is typed in the dialog's field.</summary>
    internal void NameChanged(string value) => _nameDraft = value;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _handler = Handle;
        Keys.Handler = _handler;
        Selection.Changed += OnSelectionChanged;
        Playback.Changed += OnPlaybackChanged;
    }

    /// <inheritdoc />
    protected override void OnParametersSet() => ReadSelection();

    /// <inheritdoc />
    protected override void OnAfterRender(bool firstRender)
    {
        _shownSection = CurrentSection?.Id;
        _canSplit = CanSplit(Playback.Position);
    }

    private static MenuItem Item(Shortcut shortcut, string label, bool disabled, bool destructive = false) =>
        new(shortcut.Id, label, shortcut.Display, destructive, disabled);

    private async Task EditClipAsync(string id)
    {
        if (Drags.Current is not null || SelectedClip is not { } clip || Selection.Track is not { } track)
        {
            return;
        }
        if (id == Shortcuts.ClipDelete.Id)
        {
            await OnceAsync(() => Actions.DeleteClip(clip));
            return;
        }
        bool split = id == Shortcuts.ClipSplit.Id;
        double at = Playback.Position;
        if (split && !CanSplit(at))
        {
            return;
        }
        await OnceAsync(async () =>
        {
            EditResult result = await (split ? Actions.SplitClip(clip, at) : Actions.DuplicateClip(clip));
            if (result.Succeeded && result.Created.Count > 0 && Selection.Track == track && Selection.Clip == clip)
            {
                Selection.SelectClip(track, ClipId.From(result.Created[0]));
            }
            return result;
        });
    }

    private async Task AddSectionAsync()
    {
        if (CurrentSection is not null)
        {
            return;
        }
        double start = Playback.Position;
        await OnceAsync(() => Actions.Sections.Add(start));
    }

    private async Task OnceAsync(Func<Task<EditResult>> edit)
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        try
        {
            await edit();
        }
        finally
        {
            _busy = false;
        }
    }

    private void BeginRename(string name, SectionId? section, GroupId? group)
    {
        _renamingSection = section;
        _renamingGroup = group;
        _nameDraft = name;
        _renameError = null;
    }

    internal async Task RemoveAsync()
    {
        if (!Actions.CanEdit || _busy || RemovalTarget is not { } track)
        {
            return;
        }
        _busy = true;
        try
        {
            EditResult result = await Actions.RemoveTrack(track.Id);
            if (result.Succeeded)
            {
                RemovalOpenChanged(false);
            }
            else
            {
                _removeError = result.Refusal;
            }
        }
        finally
        {
            _busy = false;
        }
    }

    internal void RemovalOpenChanged(bool open)
    {
        if (!open)
        {
            _removing = null;
            _removeError = null;
        }
    }

    private void CloseRename()
    {
        _renamingSection = null;
        _renamingGroup = null;
        _renameError = null;
    }

    private void RenameOpenChanged(bool open)
    {
        if (!open)
        {
            CloseRename();
        }
    }

    // The dialog has closed, so the focus goes back to the menu's button it was opened from.
    private void RestoreFocus() => Focus.FocusIn(MenuId, "button");

    private void ReadSelection()
    {
        _selectedAudio = Selection.Clip is { } id ? SelectedTrack?.Clips.FirstOrDefault(clip => clip.Id == id) : null;
    }

    private void OnSelectionChanged()
    {
        ReadSelection();
        _ = InvokeAsync(StateHasChanged);
    }

    // Redraw only on section changes and when crossing a split boundary, without scanning clips on each tick.
    private void OnPlaybackChanged()
    {
        if (CurrentSection?.Id != _shownSection || CanSplit(Playback.Position) != _canSplit)
        {
            _shownSection = CurrentSection?.Id;
            _canSplit = CanSplit(Playback.Position);
            _ = InvokeAsync(StateHasChanged);
        }
    }
}
