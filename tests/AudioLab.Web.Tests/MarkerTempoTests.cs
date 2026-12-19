using System.Reflection;
using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Web.Components;
using AudioLab.Web.Interop;
using AudioLab.Web.Pages;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Web.Tests;

/// <summary>The tempo and meter cells of the counter, the ruler's marker menu and the page's M: each change is exactly one command, in one
/// gesture where it is a value or an add, and what the screen shows afterwards is the document the server sent back.</summary>
public sealed class MarkerTempoTests
{
    private const string TempoCell = "counter-tempo";

    private const string TempoInput = "counter-input-tempo";

    private const string MeterCell = "counter-time-signature";

    private const string MeterInput = "counter-input-time-signature";

    private readonly FakeProjectHub _hub = new();

    private readonly DrivenPointer _pointer = new();

    /// <summary>The cap on drawn bar lines never cuts off a late tempo handle or its four trailing bars.</summary>
    [Fact]
    public void ATempoChangeBeyondTheGridStillHasTrailingSpace()
    {
        TempoChange point = new(TempoChangeId.From("tc_late"), 5000, 60);
        ProjectDocument song = Song.Empty(changes: [point]);
        Assert.Equal(5016, SessionExtent.LengthSeconds(song));
        Assert.Equal(BarGrid.MaximumBars, BarGrid.Lines(song, 5016).Count);
    }

    /// <summary>A tempo change after the last clip remains reachable and has its exact time on the ruler.</summary>
    [Fact]
    public async Task ANewTempoChangeExtendsTheRulerAndAppearsAtItsAbsoluteTime()
    {
        (LiveProject live, SessionActions actions) = await OpenAsync();
        await using (live)
        {
            TempoChange point = new(TempoChangeId.From("tc_1"), 500.25, 90.5);
            AnswerWith(Song.Empty(changes: [point]));
            await actions.Timeline.AddChange(point.Time, point.Bpm);
            AddTempoChange sent = AssertOneCommandInOneGesture<AddTempoChange>("tempo_change_add");
            Assert.Equal(point.Time, sent.Time);
            Assert.Equal(point.Bpm, sent.Bpm);
            double length = SessionExtent.LengthSeconds(live.Document!);
            Assert.True(length > point.Time);
            RenderedMarkup row = await RenderedMarkup.OfAsync<RulerRow>(new Dictionary<string, object?>
            {
                ["Kind"] = RulerRowKind.Tempo,
                ["Document"] = live.Document,
                ["Length"] = length,
                ["Colors"] = new TrackColorMap([.. Enumerable.Repeat("#ee6d86", 12)]),
            });
            Assert.Contains("90.50 BPM at 0:08:20.250", row.Values("aria-label"));
        }
    }

    /// <summary>Each confirmed tempo point edit addresses the same id without changing the project tempo.</summary>
    [Theory]
    [InlineData("tempo_change_move")]
    [InlineData("tempo_change_set_bpm")]
    [InlineData("tempo_change_remove")]
    public async Task ATempoPointEditSendsOneTargetedCommand(string expected)
    {
        (LiveProject live, SessionActions actions) = await OpenAsync();
        await using (live)
        {
            TempoChangeId id = TempoChangeId.From("tc_1");
            await (expected switch
            {
                "tempo_change_move" => actions.Timeline.MoveChange(id, 8.5),
                "tempo_change_set_bpm" => actions.Timeline.ChangeBpm(id, 142),
                _ => actions.Timeline.DeleteChange(id),
            });
            (string name, string json, _) = Assert.Single(_hub.Sent);
            Assert.Equal(expected, name);
            Command? command = CoreCommands.CreateRegistry().Parse(name, json).Command;
            Assert.True(command switch
            {
                MoveTempoChange move => move.Change == id && move.Time == 8.5,
                SetTempoChangeBpm set => set.Change == id && set.Bpm == 142,
                RemoveTempoChange remove => remove.Change == id,
                _ => false,
            });
        }
    }

    /// <summary>A tempo typed into the counter is one tempo_set_bpm in one gesture, and the counter then shows the server's tempo.</summary>
    [Fact]
    public async Task ATypedTempoIsOneCommandInOneGestureAndTheCounterShowsTheNewTempo()
    {
        (LiveProject live, SessionActions actions) = await OpenAsync();
        await using (live)
        {
            // The server's document differs from what was typed, so what is shown afterwards can only have come from the model.
            AnswerWith(Song.Empty(bpm: 129));
            RenderedMarkup counter = await CounterAsync(live, actions);

            await counter.RaiseOnAsync(TempoCell, "onclick", new MouseEventArgs());
            await counter.RaiseOnAsync(TempoInput, "oninput", new ChangeEventArgs { Value = "128" });
            await counter.RaiseOnAsync(TempoInput, "onkeydown", new KeyboardEventArgs { Key = "Enter" });

            SetTempoBpm sent = AssertOneCommandInOneGesture<SetTempoBpm>("tempo_set_bpm");
            Assert.Equal(128, sent.Bpm);
            Assert.DoesNotContain("129.00", counter.Texts);
            await counter.RenderAgainAsync(Parameters(live, actions));
            Assert.Contains("129.00", counter.Texts);
            Assert.Contains("Tempo", counter.Values("aria-label"));
            Assert.Contains("129", counter.Values("aria-valuenow"));
            await counter.DisposeServicesAsync();
        }
    }

    /// <summary>A drag up the tempo cell sends one tempo_set_bpm on release, in one gesture, a step for every two pixels.</summary>
    [Fact]
    public async Task ADragOnTheTempoIsOneCommandOnReleaseInOneGesture()
    {
        (LiveProject live, SessionActions actions) = await OpenAsync();
        await using (live)
        {
            // The drag's own preview writes 130.00, so the server answers with another tempo to show that the model is what is drawn after.
            AnswerWith(Song.Empty(bpm: 131));
            RenderedMarkup counter = await CounterAsync(live, actions);

            await counter.RaiseOnAsync(TempoCell, "onpointerdown", new PointerEventArgs { Button = 0, ClientY = 300 });
            _pointer.Move(0, 290);
            _pointer.Move(0, 280);
            Assert.Empty(_hub.Sent);
            _pointer.Release(0, 280);
            await WaitForAsync(() => _hub.Calls.Count > 0 && _hub.Calls[^1].StartsWith("end ", StringComparison.Ordinal));

            SetTempoBpm sent = AssertOneCommandInOneGesture<SetTempoBpm>("tempo_set_bpm");
            Assert.Equal(130, sent.Bpm);
            Assert.DoesNotContain("131.00", counter.Texts);
            await counter.RenderAgainAsync(Parameters(live, actions));
            Assert.Contains("131.00", counter.Texts);
            await counter.DisposeServicesAsync();
        }
    }

    /// <summary>A tempo typed as it already is, or as text that is not a number, sends nothing.</summary>
    [Fact]
    public async Task AnUnchangedOrUnreadableTempoSendsNothing()
    {
        (LiveProject live, SessionActions actions) = await OpenAsync();
        await using (live)
        {
            RenderedMarkup counter = await CounterAsync(live, actions);

            await counter.RaiseOnAsync(TempoCell, "onclick", new MouseEventArgs());
            await counter.RaiseOnAsync(TempoInput, "oninput", new ChangeEventArgs { Value = "120" });
            await counter.RaiseOnAsync(TempoInput, "onkeydown", new KeyboardEventArgs { Key = "Enter" });
            await counter.RaiseOnAsync(TempoCell, "onclick", new MouseEventArgs());
            await counter.RaiseOnAsync(TempoInput, "oninput", new ChangeEventArgs { Value = "fast" });
            await counter.RaiseOnAsync(TempoInput, "onkeydown", new KeyboardEventArgs { Key = "Enter" });

            Assert.Empty(_hub.Sent);
            Assert.Contains("true", counter.Values("aria-invalid"));
            await counter.DisposeServicesAsync();
        }
    }

    /// <summary>A time signature typed into the counter is one time_signature_set in one gesture, and the counter then shows it.</summary>
    [Fact]
    public async Task ATypedTimeSignatureIsOneCommandAndTheCounterShowsIt()
    {
        (LiveProject live, SessionActions actions) = await OpenAsync();
        await using (live)
        {
            AnswerWith(Song.Empty() with { TimeSignature = new TimeSignature(7, 8) });
            RenderedMarkup counter = await CounterAsync(live, actions);

            await counter.RaiseOnAsync(MeterCell, "onclick", new MouseEventArgs());
            await counter.RaiseOnAsync(MeterInput, "oninput", new ChangeEventArgs { Value = "6/8" });
            await counter.RaiseOnAsync(MeterInput, "onkeydown", new KeyboardEventArgs { Key = "Enter" });

            SetTimeSignature sent = AssertOneCommandInOneGesture<SetTimeSignature>("time_signature_set");
            Assert.Equal((6, 8), (sent.Numerator, sent.Denominator));
            Assert.DoesNotContain("7/8", counter.Texts);
            await counter.RenderAgainAsync(Parameters(live, actions));
            Assert.Contains("7/8", counter.Texts);
            await counter.DisposeServicesAsync();
        }
    }

    /// <summary>Add marker here on the ruler is one marker_add at the press in one gesture, and the markers row then draws the marker.</summary>
    [Fact]
    public async Task AddingAMarkerFromTheRulerIsOneCommandInOneGestureAndTheRowDrawsIt()
    {
        (LiveProject live, SessionActions actions) = await OpenAsync();
        await using (live)
        {
            Marker added = new() { Id = MarkerId.From("mrk_1"), Time = 4, Name = "Marker 1" };
            AnswerWith(Song.Empty() with { Markers = [added] });
            MenuItem add = Assert.Single(RulerMenu.Items(null, canEdit: true));

            await RulerMenu.ChooseAsync(add, 4, null, actions.Timeline, _ => { });

            AddMarker sent = AssertOneCommandInOneGesture<AddMarker>("marker_add");
            Assert.Equal(4, sent.Time);
            Assert.Null(sent.Name);
            RenderedMarkup row = await RenderedMarkup.OfAsync<RulerRow>(new Dictionary<string, object?>
            {
                ["Kind"] = RulerRowKind.Markers,
                ["Document"] = live.Document,
                ["Length"] = 10.0,
                ["Colors"] = new TrackColorMap([.. Enumerable.Repeat("#ee6d86", 12)]),
            });
            Assert.Contains("Marker 1", row.Texts);
            Assert.Contains(RulerRow.MarkerElementId(added.Id), row.Values("id"));
        }
    }

    /// <summary>Stepping skips the current marker even when the playhead rounded to an audio frame. It never wraps.</summary>
    [Fact]
    public void MarkerStepsRevealAnOffscreenDestinationWithoutEnablingFollow()
    {
        Marker[] markers =
        [
            new() { Id = MarkerId.From("mrk_1"), Time = 0, Name = "Intro" },
            new() { Id = MarkerId.From("mrk_2"), Time = 4, Name = "Verse" },
            new() { Id = MarkerId.From("mrk_3"), Time = 15, Name = "Chorus" },
        ];
        Assert.Null(RulerMenu.Adjacent(markers, 0, false));
        Assert.Equal(0, RulerMenu.Adjacent(markers, 4.00002, false));
        Assert.Equal(15, RulerMenu.Adjacent(markers, 3.99998, true));
        Assert.Null(RulerMenu.Adjacent(markers, 15, true));
        TimelineZoom zoom = new();
        Assert.Null(zoom.Page(15, 0, 100));
        Assert.True(zoom.Reveal(15, 0, 100) > 0);
        Assert.Null(zoom.Reveal(0, 0, 100));
    }

    /// <summary>Each property addresses the same marker with one typed command and no extra rename.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APositionOrColourChangeSendsOnlyThatProperty(bool move)
    {
        (LiveProject live, SessionActions actions) = await OpenAsync();
        await using (live)
        {
            MarkerId marker = MarkerId.From("mrk_1");
            if (move)
            {
                await actions.Timeline.MoveMarker(marker, 4.25);
            }
            else
            {
                await actions.Timeline.MarkerColor(marker, "#d97f61");
            }
            (string command, string json, _) = Assert.Single(_hub.Sent);
            Command? sent = CoreCommands.CreateRegistry().Parse(command, json).Command;
            if (move)
            {
                MoveMarker moved = Assert.IsType<MoveMarker>(sent);
                Assert.Equal(marker, moved.Marker);
                Assert.Equal(4.25, moved.Time);
            }
            else
            {
                SetMarkerColor painted = Assert.IsType<SetMarkerColor>(sent);
                Assert.Equal(marker, painted.Marker);
                Assert.Equal("#d97f61", painted.Color);
            }
        }
    }

    /// <summary>On a marker the menu offers edit and then delete, last and destructive. Delete is one marker_remove.</summary>
    [Fact]
    public async Task OnAMarkerTheMenuRenamesOrDeletesIt()
    {
        (LiveProject live, SessionActions actions) = await OpenAsync();
        await using (live)
        {
            MarkerId marker = MarkerId.From("mrk_1");
            IReadOnlyList<MenuItem> items = RulerMenu.Items(marker, canEdit: true);
            Assert.Equal([Shortcuts.MarkerRename.Id, Shortcuts.MarkerDelete.Id], items.Select(item => item.Id));
            Assert.True(items[1].Destructive);
            List<MarkerId> renamed = [];

            await RulerMenu.ChooseAsync(items[0], 0, marker, actions.Timeline, renamed.Add);
            Assert.Equal([marker], renamed);
            Assert.Empty(_hub.Sent);

            await RulerMenu.ChooseAsync(items[1], 0, marker, actions.Timeline, renamed.Add);
            (string command, string json, _) = Assert.Single(_hub.Sent);
            Assert.Equal("marker_remove", command);
            Assert.Equal(marker, Assert.IsType<RemoveMarker>(CoreCommands.CreateRegistry().Parse(command, json).Command).Marker);
            Assert.All(RulerMenu.Items(marker, canEdit: false), item => Assert.True(item.Disabled));
        }
    }

    /// <summary>M on the session page adds one marker at the playhead, in one gesture, and a held M adds no more.</summary>
    [Fact]
    public async Task MAddsOneMarkerAtThePlayheadInOneGesture()
    {
        _hub.Reply = new CommandReply(true, false, 1, [], []);
        FakeAudioHost host = new();
        HttpClient http = new() { BaseAddress = new Uri("http://example.test/") };
        PlaybackService playback = new(host, http, TimeProvider.System);
        RenderedMarkup page = await RenderedMarkup.StartAsync<SessionPage>(
            new Dictionary<string, object?> { ["Id"] = "song" },
            services =>
            {
                services.AddSingleton<IAudioHost>(host);
                services.AddSingleton<IProjectHubFactory>(new FakeHubFactory(_hub));
                services.AddSingleton(playback);
                services.AddSingleton<IAutomationModeRules, ScreenAutomationModes>();
                SessionServices.Add(services, http);
            });
        SessionPage session = page.Component<SessionPage>();
        KeyChord m = new("m", false, true, false);

        // The page edits once it has joined the project; until then the key is not its to take.
        bool taken = false;
        for (int tries = 0; tries < 200 && !taken; tries++)
        {
            playback.Seek(4.25);
            taken = await page.Dispatcher.InvokeAsync(() => Press(session, m));
            if (!taken)
            {
                await Task.Delay(10);
            }
        }
        Assert.True(taken);
        await WaitForAsync(() => _hub.Calls.Count > 0 && _hub.Calls[^1].StartsWith("end ", StringComparison.Ordinal));
        await page.Dispatcher.InvokeAsync(() => Press(session, m with { Repeat = true }));

        AddMarker sent = AssertOneCommandInOneGesture<AddMarker>("marker_add");
        Assert.Equal(4.25, sent.Time);
        await page.DisposeServicesAsync();
    }

    private static bool Press(SessionPage page, KeyChord chord) =>
        (bool)typeof(SessionPage).GetMethod("Press", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [chord])!;

    private async Task<(LiveProject Live, SessionActions Actions)> OpenAsync()
    {
        LiveProject live = new(new FakeHubFactory(_hub), new CommandSender(CoreCommands.CreateRegistry()));
        await live.OpenAsync("song");
        _hub.Calls.Clear();
        SessionEditor editor = new(live);
        SessionActions actions = new() { CanEdit = true, Timeline = TimelineActions.For(editor, edit => edit) };
        return (live, actions);
    }

    // The server applies the command and pushes the revision it made before it answers, as the hub does.
    private void AnswerWith(ProjectDocument after)
    {
        _hub.Reply = new CommandReply(true, true, 2, [], ["mrk_1"]);
        _hub.BeforeApplyReturns = () =>
        {
            _hub.Push(new ProjectChange("song", 2, ProjectJson.Write(after), "edit"));
            return Task.CompletedTask;
        };
    }

    private T AssertOneCommandInOneGesture<T>(string name)
        where T : Command
    {
        (string command, string json, string? gesture) = Assert.Single(_hub.Sent);
        Assert.Equal(name, command);
        Assert.NotNull(gesture);
        Assert.Equal($"end song {gesture}", _hub.Calls[^1]);
        return Assert.IsType<T>(CoreCommands.CreateRegistry().Parse(command, json).Command);
    }

    private Task<RenderedMarkup> CounterAsync(LiveProject live, SessionActions actions)
    {
        return RenderedMarkup.StartAsync<TransportCounter>(
            Parameters(live, actions),
            services =>
            {
                NoElementServices.Add(services);
                services.AddSingleton<IPointerTracker>(_pointer);
            });
    }

    private static Dictionary<string, object?> Parameters(LiveProject live, SessionActions actions) => new()
    {
        ["Document"] = live.Document,
        ["Actions"] = actions,
    };

    private static async Task WaitForAsync(Func<bool> done)
    {
        for (int tries = 0; tries < 200 && !done(); tries++)
        {
            await Task.Delay(10);
        }
        Assert.True(done());
    }
}
