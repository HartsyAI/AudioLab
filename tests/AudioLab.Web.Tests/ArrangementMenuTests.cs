using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Web.Components;
using AudioLab.Web.Interop;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Web.Tests;

/// <summary>The section and group menu: each command sends exactly one command in one gesture, and what the menu shows afterwards is the
/// document the server answered with.</summary>
public sealed class ArrangementMenuTests
{
    private static readonly CommandRegistry _registry = CoreCommands.CreateRegistry();

    private static readonly TrackId _one = TrackId.From("t1");

    private static readonly TrackId _two = TrackId.From("t2");

    /// <summary>Split is inactive on either edge and selects the new right piece when the cut succeeds.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task SplitOnlySendsInsideTheSelectedAudio(double at)
    {
        AudioClip audio = Song.Audio("a1", 0, 2);
        ProjectDocument song = Song.Empty().With(Song.NewTrack("t1", 64, audio));
        await using Opened opened = await OpenAsync(song, _one, clip: audio.Id, at: at);
        Assert.Equal(at != 1, opened.Item(Shortcuts.ClipSplit.Id).Disabled);
        await opened.RunAsync(Shortcuts.ClipSplit.Id);
        if (at != 1)
        {
            Assert.Empty(opened.Hub.Sent);
            return;
        }
        Assert.Equal(at, opened.SentOnce<SplitClip>("clip_split").At);
        Track track = opened.Live.Document!.Tracks[0];
        Assert.Equal(2, track.Clips.Count);
        Assert.Equal(audio.Id, track.Clips[0].Id);
        Assert.Equal(track.Clips[1].Id, opened.Selection.Clip);
    }

    /// <summary>Duplicating MIDI selects the copy; the audio split command is never available.</summary>
    [Fact]
    public async Task DuplicateMidiSelectsTheNewClip()
    {
        MidiClip midi = Song.Midi("m1", 0, 2);
        await using Opened opened = await OpenAsync(Song.Empty().With(Song.WithMidi("t1", midi)), _one, clip: midi.Id, at: 1);
        Assert.True(opened.Item(Shortcuts.ClipSplit.Id).Disabled);
        await opened.RunAsync(Shortcuts.ClipSplit.Id);
        await opened.RunAsync(Shortcuts.ClipDuplicate.Id);
        Assert.Equal(midi.Id, opened.SentOnce<DuplicateClip>("clip_duplicate").Clip);
        Assert.Equal(opened.Live.Document!.Tracks[0].MidiClips[1].Id, opened.Selection.Clip);
    }

    /// <summary>Shuffle delete closes the gap on the selected track without changing the other track.</summary>
    [Fact]
    public async Task DeleteMidiInShuffleClosesJustItsOwnGap()
    {
        MidiClip midi = Song.Midi("m1", 0, 2);
        ProjectDocument song = Song.Empty().With(
            Song.WithMidi("t1", midi, Song.Midi("m2", 3, 1)), Song.WithMidi("t2", Song.Midi("m3", 3, 1)));
        song = song with { View = song.View with { EditMode = EditMode.Shuffle } };
        await using Opened opened = await OpenAsync(song, _one, clip: midi.Id);
        await opened.RunAsync(Shortcuts.ClipDelete.Id);
        Assert.Equal(midi.Id, opened.SentOnce<DeleteClip>("clip_delete").Clip);
        Assert.Equal(1, Assert.Single(opened.Live.Document!.Tracks[0].MidiClips).Start);
        Assert.Equal(song.Tracks[1], opened.Live.Document.Tracks[1]);
        Assert.True(opened.Item(Shortcuts.ClipDelete.Id).Disabled);
    }

    /// <summary>The menu sends one command to copy the selected track.</summary>
    [Fact]
    public async Task DuplicateTrackKeepsTheOriginalAndAddsTheCopyAfterIt()
    {
        await using Opened opened = await OpenAsync(Grouped(), _one);
        await opened.RunAsync(Shortcuts.TrackDuplicate.Id);
        Assert.Equal("track_duplicate", Assert.Single(opened.Hub.Sent).Command);
        Assert.Equal(_one, opened.Live.Document!.Tracks[0].Id);
        Assert.Equal("t1 (copy)", opened.Live.Document.Tracks[1].Name);
        Assert.Equal(_two, opened.Live.Document.Tracks[2].Id);
    }

    /// <summary>A track moves just once, keeps its identity and stops at the boundary.</summary>
    [Fact]
    public async Task TracksMoveWithinTheListAndSkipWholeGroups()
    {
        await using Opened opened = await OpenAsync(Grouped(), _two);
        Assert.True(opened.Item(Shortcuts.TrackDown.Id).Disabled);
        await opened.RunAsync(Shortcuts.TrackUp.Id);
        Assert.Equal(_two, opened.Live.Document!.Tracks[0].Id);
        Assert.True(opened.Item(Shortcuts.TrackUp.Id).Disabled);
        await opened.RunAsync(Shortcuts.TrackUp.Id);
        Assert.Equal("track_move", Assert.Single(opened.Hub.Sent).Command);
        await opened.RunAsync(Shortcuts.TrackDown.Id);
        Assert.Equal(_two, opened.Live.Document!.Tracks[1].Id);
        Assert.Equal(2, opened.Hub.Sent.Count);
    }

    /// <summary>Selecting any member moves the whole group and preserves the order of both groups.</summary>
    [Fact]
    public async Task GroupsMoveAsBlocksAndStopAtEachBoundary()
    {
        TrackId three = TrackId.From("t3");
        TrackId four = TrackId.From("t4");
        ProjectDocument song = Song.Empty().With(Song.NewTrack("t1"), Song.NewTrack("t2"), Song.NewTrack("t3"), Song.NewTrack("t4"));
        song = Apply(song, new CreateGroup { Project = song.Id, Tracks = [_one, _two], Name = "Drums" });
        song = Apply(song, new CreateGroup { Project = song.Id, Tracks = [three, four], Name = "Keys" });
        await using Opened opened = await OpenAsync(song, _two);
        Assert.True(opened.Item(Shortcuts.GroupUp.Id).Disabled);
        await opened.RunAsync(Shortcuts.GroupUp.Id);
        await opened.RunAsync(Shortcuts.GroupDown.Id);
        Assert.Equal("group_move", Assert.Single(opened.Hub.Sent).Command);
        Assert.Equal([three, four, _one, _two], opened.Live.Document!.Tracks.Select(track => track.Id));
        Assert.Equal("Drums", opened.Menu.SelectedGroup?.Name);
        Assert.True(opened.Item(Shortcuts.GroupDown.Id).Disabled);
        await opened.RunAsync(Shortcuts.GroupDown.Id);
        await opened.RunAsync(Shortcuts.GroupUp.Id);
        Assert.Equal(2, opened.Hub.Sent.Count);
        Assert.Equal(song.Tracks, opened.Live.Document.Tracks);
    }

    /// <summary>A track outside a group cannot move a neighbouring group.</summary>
    [Fact]
    public async Task AnUngroupedTrackDisablesGroupMoves()
    {
        await using Opened opened = await OpenAsync(Grouped(), _two);
        Assert.True(opened.Item(Shortcuts.GroupUp.Id).Disabled);
        Assert.True(opened.Item(Shortcuts.GroupDown.Id).Disabled);
        await opened.RunAsync(Shortcuts.GroupUp.Id);
        Assert.Empty(opened.Hub.Sent);
    }

    /// <summary>The only member of a group cannot jump outside it by moving one step.</summary>
    [Fact]
    public async Task AGroupedTrackCannotLeaveItsGroupByMoving()
    {
        await using Opened opened = await OpenAsync(Grouped(), _one);
        Assert.True(opened.Item(Shortcuts.TrackDown.Id).Disabled);
        await opened.RunAsync(Shortcuts.TrackDown.Id);
        Assert.Empty(opened.Hub.Sent);
    }

    /// <summary>Only confirming the dialog removes the selected track. The server cleans up its empty group.</summary>
    [Fact]
    public async Task RemovalCanBeCancelledAndConfirmedOnlyOnce()
    {
        await using Opened opened = await OpenAsync(Grouped(), _one);
        Assert.True(opened.Item(Shortcuts.TrackRemove.Id).Destructive);
        await opened.RunAsync(Shortcuts.TrackRemove.Id);
        Assert.True(opened.Menu.Removing);
        await opened.Render.RunAsync(() => opened.Menu.RemovalOpenChanged(false));
        await opened.Render.RunAsync(opened.Menu.RemoveAsync);
        Assert.Empty(opened.Hub.Sent);
        await opened.RunAsync(Shortcuts.TrackRemove.Id);
        await opened.Render.RunAsync(opened.Menu.RemoveAsync);
        await opened.Render.RunAsync(opened.Menu.RemoveAsync);
        Assert.False(opened.Menu.Removing);
        Assert.Equal("track_remove", Assert.Single(opened.Hub.Sent).Command);
        Assert.Equal(_two, Assert.Single(opened.Live.Document!.Tracks).Id);
        Assert.Empty(opened.Live.Document.Groups);
    }

    /// <summary>Add section at playhead sends one section_add at the playhead, and the menu then offers to rename the new section.</summary>
    [Fact]
    public async Task AddSectionSendsOneCommandAndTheMenuShowsTheNewSection()
    {
        await using Opened opened = await OpenAsync(Song.Empty().With(Song.NewTrack("t1")));

        await opened.RunAsync(Shortcuts.SectionAdd.Id);

        AddSection sent = opened.SentOnce<AddSection>("section_add");
        Assert.Equal(0, sent.Start);
        Section section = Assert.Single(opened.Live.Document!.Sections);
        Assert.Equal(section.Id, opened.Menu.CurrentSection?.Id);
        Assert.False(opened.Item(Shortcuts.SectionRename.Id).Disabled);
        Assert.Equal($"Rename section {section.Name}", opened.Item(Shortcuts.SectionRename.Id).Label);
        Assert.True(opened.Item(Shortcuts.SectionAdd.Id).Disabled);
    }

    /// <summary>A rename sends one section_rename with the typed name, closes the dialog, and the menu shows the new name.</summary>
    [Fact]
    public async Task RenameSectionSendsOneCommandAndTheMenuShowsTheNewName()
    {
        ProjectDocument document = Apply(Song.Empty(), new AddSection { Project = ProjectId.From("song"), Start = 0, Name = "Intro" });
        await using Opened opened = await OpenAsync(document);

        await opened.RunAsync(Shortcuts.SectionRename.Id);
        Assert.True(opened.Menu.Renaming);
        Assert.Equal("Intro", opened.Menu.NameDraft);
        await opened.Render.RunAsync(() => opened.Menu.NameChanged(" Verse "));
        await opened.Render.RunAsync(opened.Menu.RenameAsync);
        await opened.RenderAgainAsync();

        Assert.Equal("Verse", opened.SentOnce<RenameSection>("section_rename").Name);
        Assert.False(opened.Menu.Renaming);
        Assert.Equal("Verse", Assert.Single(opened.Live.Document!.Sections).Name);
        Assert.Equal("Rename section Verse", opened.Item(Shortcuts.SectionRename.Id).Label);
    }

    /// <summary>A name that did not change sends nothing and closes the dialog.</summary>
    [Fact]
    public async Task AnUnchangedNameSendsNothing()
    {
        ProjectDocument document = Apply(Song.Empty(), new AddSection { Project = ProjectId.From("song"), Start = 0, Name = "Intro" });
        await using Opened opened = await OpenAsync(document);

        await opened.RunAsync(Shortcuts.SectionRename.Id);
        await opened.Render.RunAsync(() => opened.Menu.NameChanged("Intro "));
        await opened.Render.RunAsync(opened.Menu.RenameAsync);

        Assert.Empty(opened.Hub.Sent);
        Assert.False(opened.Menu.Renaming);
    }

    /// <summary>A refused rename sends one command and keeps the dialog open with the server's reason.</summary>
    [Fact]
    public async Task ARefusedRenameKeepsTheDialogWithTheReason()
    {
        ProjectDocument document = Apply(Song.Empty(), new AddSection { Project = ProjectId.From("song"), Start = 0, Name = "Intro" });
        await using Opened opened = await OpenAsync(document, serve: false);
        opened.Hub.Reply = FakeProjectHub.Refused(CommandErrorCode.Rejected, "a section name may not be blank.");

        await opened.RunAsync(Shortcuts.SectionRename.Id);
        await opened.Render.RunAsync(() => opened.Menu.NameChanged("Verse"));
        await opened.Render.RunAsync(opened.Menu.RenameAsync);

        Assert.Single(opened.Hub.Sent);
        Assert.True(opened.Menu.Renaming);
        Assert.Equal("A section name may not be blank.", opened.Menu.RenameError);
    }

    /// <summary>Delete section sends one section_remove for the section under the playhead, and the menu then has none to act on.</summary>
    [Fact]
    public async Task DeleteSectionSendsOneCommandAndTheMenuHasNoSectionLeft()
    {
        ProjectDocument document = Apply(Song.Empty(), new AddSection { Project = ProjectId.From("song"), Start = 0, Name = "Intro" });
        await using Opened opened = await OpenAsync(document);
        SectionId intro = document.Sections[0].Id;

        await opened.RunAsync(Shortcuts.SectionDelete.Id);

        Assert.Equal(intro, opened.SentOnce<RemoveSection>("section_remove").Section);
        Assert.Empty(opened.Live.Document!.Sections);
        MenuItem delete = opened.Item(Shortcuts.SectionDelete.Id);
        Assert.Equal("Delete section", delete.Label);
        Assert.True(delete.Disabled);
        Assert.True(delete.Destructive);
    }

    /// <summary>New group sends one group_create with the selected track, and the menu then names the track's new group.</summary>
    [Fact]
    public async Task NewGroupSendsOneCommandWithTheSelectedTrack()
    {
        await using Opened opened = await OpenAsync(Song.Empty().With(Song.NewTrack("t1"), Song.NewTrack("t2")), _one);

        await opened.RunAsync(Shortcuts.GroupCreate.Id);

        Assert.Equal([_one], opened.SentOnce<CreateGroup>("group_create").Tracks);
        TrackGroup group = Assert.Single(opened.Live.Document!.Groups);
        Assert.Equal(group.Id, opened.Menu.SelectedGroup?.Id);
        Assert.Equal($"Rename group {group.Name}", opened.Item(Shortcuts.GroupRename.Id).Label);
        Assert.Equal($"Take t1 out of {group.Name}", opened.Item(Shortcuts.GroupLeave.Id).Label);
    }

    /// <summary>Each other group is a choice with no shortcut; choosing it sends one group_assign, and the track is then in that group.</summary>
    [Fact]
    public async Task MovingATrackIntoAGroupSendsOneAssign()
    {
        await using Opened opened = await OpenAsync(Grouped(), _two);
        GroupId drums = opened.Live.Document!.Groups[0].Id;

        MenuItem move = opened.Menu.Items.Single(item => item.Label == "Move t2 into Drums");
        Assert.Equal(string.Empty, move.Shortcut);
        await opened.Render.RunAsync(() => opened.Menu.ChooseAsync(move));
        await opened.RenderAgainAsync();

        AssignToGroup sent = opened.SentOnce<AssignToGroup>("group_assign");
        Assert.Equal([_two], sent.Tracks);
        Assert.Equal(drums, sent.Group);
        Assert.Equal(drums, opened.Live.Document!.Tracks.Single(track => track.Id == _two).Group);
        Assert.Equal("Take t2 out of Drums", opened.Item(Shortcuts.GroupLeave.Id).Label);
        Assert.DoesNotContain(opened.Menu.Items, item => item.Label.StartsWith("Move t2 into", StringComparison.Ordinal));
    }

    /// <summary>Taking a track out of its group sends one group_assign with no group, and the track then has none.</summary>
    [Fact]
    public async Task TakingATrackOutOfItsGroupSendsOneAssignWithNoGroup()
    {
        await using Opened opened = await OpenAsync(Grouped(), _one);

        await opened.RunAsync(Shortcuts.GroupLeave.Id);

        AssignToGroup sent = opened.SentOnce<AssignToGroup>("group_assign");
        Assert.Equal([_one], sent.Tracks);
        Assert.Null(sent.Group);
        Assert.Null(opened.Menu.SelectedGroup);
        Assert.True(opened.Item(Shortcuts.GroupRename.Id).Disabled);
    }

    /// <summary>Rename group sends one group_rename, and the menu then shows the new name.</summary>
    [Fact]
    public async Task RenameGroupSendsOneCommandAndTheMenuShowsTheNewName()
    {
        await using Opened opened = await OpenAsync(Grouped(), _one);

        await opened.RunAsync(Shortcuts.GroupRename.Id);
        Assert.Equal("Drums", opened.Menu.NameDraft);
        await opened.Render.RunAsync(() => opened.Menu.NameChanged("Kit"));
        await opened.Render.RunAsync(opened.Menu.RenameAsync);
        await opened.RenderAgainAsync();

        Assert.Equal("Kit", opened.SentOnce<RenameGroup>("group_rename").Name);
        Assert.Equal("Kit", Assert.Single(opened.Live.Document!.Groups).Name);
        Assert.Equal("Rename group Kit", opened.Item(Shortcuts.GroupRename.Id).Label);
    }

    /// <summary>Ungroup sends one group_ungroup; the group is gone and the track has none.</summary>
    [Fact]
    public async Task UngroupSendsOneCommandAndTheGroupIsGone()
    {
        await using Opened opened = await OpenAsync(Grouped(), _one);
        GroupId drums = opened.Live.Document!.Groups[0].Id;

        await opened.RunAsync(Shortcuts.GroupUngroup.Id);

        Assert.Equal(drums, opened.SentOnce<Ungroup>("group_ungroup").Group);
        Assert.Empty(opened.Live.Document!.Groups);
        Assert.Null(opened.Menu.SelectedGroup);
        Assert.Equal("Ungroup", opened.Item(Shortcuts.GroupUngroup.Id).Label);
    }

    /// <summary>The add key sends one command; its repeat is taken and sends nothing, and a key whose command cannot run is not taken.</summary>
    [Fact]
    public async Task TheAddKeySendsOneCommandAndItsRepeatsNone()
    {
        await using Opened opened = await OpenAsync(Song.Empty().With(Song.NewTrack("t1")));
        bool taken = false;
        bool repeat = false;
        bool rename = true;

        await opened.Render.RunAsync(() => taken = opened.Menu.Handle(new KeyChord("s", false, false, false)));
        await opened.Render.RunAsync(() => Task.CompletedTask);
        await opened.Render.RunAsync(() => repeat = opened.Menu.Handle(new KeyChord("s", false, false, false, true)));
        await opened.Render.RunAsync(() => rename = opened.Menu.Handle(new KeyChord("g", false, true, false)));

        Assert.True(taken);
        Assert.True(repeat);
        Assert.False(rename);
        opened.SentOnce<AddSection>("section_add");
    }

    /// <summary>When the project cannot be edited every command is disabled, and running one sends nothing.</summary>
    [Fact]
    public async Task AReadOnlyScreenDisablesEveryCommandAndSendsNothing()
    {
        await using Opened opened = await OpenAsync(Grouped(), _two, editable: false);

        await opened.RunAsync(Shortcuts.SectionAdd.Id);
        await opened.RunAsync(Shortcuts.GroupCreate.Id);

        Assert.All(opened.Menu.Items, item => Assert.True(item.Disabled));
        Assert.Empty(opened.Hub.Sent);
    }

    /// <summary>Building sections must wait for confirmation, then replace the former list in one step.</summary>
    [Fact]
    public async Task SectionsFromMarkersWaitsForConfirmationAndReplacesTheFormerSection()
    {
        ProjectDocument song = Song.Empty();
        song = Apply(song, new AddSection { Project = song.Id, Name = "Old", Start = 0 });
        song = Apply(song, new AddMarker { Project = song.Id, Name = "Verse", Time = 2 });
        await using Opened opened = await OpenAsync(song);
        await opened.RunAsync("section.build");
        Assert.Empty(opened.Hub.Sent);
        await opened.Render.RunAsync(opened.Menu.ApplySectionAsync);
        opened.SentOnce<SectionsFromMarkers>("section_from_markers");
        Section section = Assert.Single(opened.Live.Document!.Sections);
        Assert.Equal(2, section.Start);
        Assert.Equal("Verse", section.Name);
        Assert.NotEqual(song.Sections[0].Id, section.Id);
    }

    /// <summary>The bulk name command touches only clips that begin within a section.</summary>
    [Fact]
    public async Task NamingClipsAfterSectionsIsOneConfirmedCommand()
    {
        AudioClip before = Song.Audio("a1", 0, 2);
        AudioClip inside = Song.Audio("a2", 3, 2);
        ProjectDocument song = Song.Empty().With(Song.NewTrack("t1", 64, before, inside));
        song = Apply(song, new AddSection { Project = song.Id, Name = "Intro", Start = 2 });
        await using Opened opened = await OpenAsync(song);
        await opened.RunAsync("section.nameClips");
        Assert.Empty(opened.Hub.Sent);
        await opened.Render.RunAsync(opened.Menu.ApplySectionAsync);
        Assert.Null(opened.SentOnce<NameClipsAfterSections>("section_name_clips").Section);
        Track track = opened.Live.Document!.Tracks[0];
        Assert.Equal(before, track.Clips[0]);
        Assert.Contains("Intro", track.Clips[1].Name, StringComparison.Ordinal);
    }

    /// <summary>Missing markers or sections leave no bulk edit to confirm.</summary>
    [Fact]
    public async Task EmptyProjectsCannotTriggerSectionTools()
    {
        await using Opened opened = await OpenAsync(Song.Empty());
        foreach (string id in new[] { "section.edit", "section.nameClips", "section.build" })
        {
            Assert.True(opened.Item(id).Disabled);
            await opened.RunAsync(id);
            await opened.Render.RunAsync(opened.Menu.ApplySectionAsync);
        }
        Assert.Empty(opened.Hub.Sent);
    }

    // Two tracks, the first in a group named Drums.
    private static ProjectDocument Grouped()
    {
        ProjectDocument document = Song.Empty().With(Song.NewTrack("t1"), Song.NewTrack("t2"));
        return Apply(document, new CreateGroup { Project = document.Id, Tracks = [_one], Name = "Drums" });
    }

    private static ProjectDocument Apply(ProjectDocument document, Command command)
    {
        CommandResult result = _registry.Execute(document, command, new IdService());
        return result.Document ?? throw new InvalidOperationException("The test's own command was refused.");
    }

    // A page of one menu over a hub that, as the server does, applies each command and sends the new revision before it answers.
    private static async Task<Opened> OpenAsync(
        ProjectDocument document, TrackId? selected = null, bool editable = true, bool serve = true, ClipId? clip = null, double at = 0)
    {
        FakeProjectHub hub = new() { JoinDocument = ProjectJson.Write(document) };
        LiveProject live = new(new FakeHubFactory(hub), new CommandSender(_registry));
        await live.OpenAsync("song");
        if (serve)
        {
            hub.BeforeApplyReturns = () =>
            {
                (string name, string json, string? _) = hub.Sent[^1];
                Command command = _registry.Parse(name, json).Command!;
                CommandResult result = _registry.Execute(live.Document!, command, new IdService());
                ProjectDocument next = result.Document ?? throw new InvalidOperationException("The menu sent a refused command.");
                hub.Push(new ProjectChange("song", live.Revision + 1, ProjectJson.Write(next), name));
                hub.Reply = new CommandReply(true, true, live.Revision, [], [.. result.Created]);
                return Task.CompletedTask;
            };
        }
        SessionActions actions = editable
            ? new SessionActions
            {
                CanEdit = true,
                Sections = SectionActions.For(new SectionEditor(live), edit => edit),
                Groups = GroupActions.For(new GroupEditor(live), edit => edit),
                MoveTrack = new SessionEditor(live).MoveTrackAsync,
                RemoveTrack = new SessionEditor(live).RemoveTrackAsync,
                DuplicateTrack = new SessionEditor(live).DuplicateTrackAsync,
                SplitClip = new SessionEditor(live).SplitClipAsync,
                DuplicateClip = new SessionEditor(live).DuplicateClipAsync,
                DeleteClip = new SessionEditor(live).DeleteClipAsync,
            }
            : SessionActions.ReadOnly("Reconnecting to the server.");
        SessionSelection selection = new();
        if (selected is { } owner && clip is { } chosen)
        {
            selection.SelectClip(owner, chosen);
        }
        else if (selected is { } track)
        {
            selection.SelectTrack(track);
        }
        HttpClient http = new() { BaseAddress = new Uri("http://example.test/") };
        RenderedMarkup render = await RenderedMarkup.StartAsync<ArrangementMenu>(
            Parameters(live.Document!, actions),
            services =>
            {
                services.AddSingleton(selection);
                SessionServices.Add(services, http);
                services.AddSingleton(_ =>
                {
                    PlaybackService playback = new(new FakeAudioHost(), http, TimeProvider.System);
                    playback.Seek(at);
                    return playback;
                });
            });
        return new Opened(hub, live, render, actions, selection);
    }

    private static Dictionary<string, object?> Parameters(ProjectDocument document, SessionActions actions) => new()
    {
        ["Document"] = document,
        ["Actions"] = actions,
    };

    private sealed class Opened(
        FakeProjectHub hub, LiveProject live, RenderedMarkup render, SessionActions actions, SessionSelection selection) : IAsyncDisposable
    {
        public SessionSelection Selection => selection;

        public FakeProjectHub Hub => hub;

        public LiveProject Live => live;

        public RenderedMarkup Render => render;

        public ArrangementMenu Menu => render.Component<ArrangementMenu>();

        public MenuItem Item(string id) => Menu.Items.Single(item => item.Id == id);

        // Runs a command as a click or a key does, then draws the menu with the document the server sent back, as the page does.
        public async Task RunAsync(string id)
        {
            await render.RunAsync(() => Menu.RunAsync(id));
            await RenderAgainAsync();
        }

        public Task RenderAgainAsync() => render.RenderAgainAsync(Parameters(live.Document!, actions));

        // Exactly one command was sent, by its wire name, inside a gesture that was then ended: one undo step.
        public TCommand SentOnce<TCommand>(string name)
            where TCommand : Command
        {
            (string command, string json, string? gesture) = Assert.Single(hub.Sent);
            Assert.Equal(name, command);
            Assert.False(string.IsNullOrEmpty(gesture));
            string ended = Assert.Single(hub.Calls, call => call.StartsWith("end ", StringComparison.Ordinal));
            Assert.EndsWith(" " + gesture, ended, StringComparison.Ordinal);
            return Assert.IsType<TCommand>(_registry.Parse(command, json).Command);
        }

        public async ValueTask DisposeAsync()
        {
            render.TakeDown();
            await render.DisposeServicesAsync();
            await live.DisposeAsync();
        }
    }
}
