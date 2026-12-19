using System.Net;
using System.Text.Json;
using AudioLab.Core.Api;
using AudioLab.Core.Model;
using AudioLab.Core.Playback;
using AudioLab.Web.Components.PianoRoll;
using AudioLab.Web.Interop;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Web.Tests;

/// <summary>The piano roll connects on request and ends a performance at most once.</summary>
public sealed class MidiKeyboardTests
{
    /// <summary>Both an explicit stop and unplugging the device save held chords to the selected instrument.</summary>
    [Theory]
    [InlineData("button")]
    [InlineData("device")]
    [InlineData("transport")]
    [InlineData("count")]
    public async Task OnePassMakesOneRequest(string stop)
    {
        Keyboard input = new();
        FakeAudioHost host = new();
        ProjectDocument project = Song.Empty().With(Song.WithMidi("keys"));
        byte[] answer = JsonSerializer.SerializeToUtf8Bytes(new MidiTakeResult("clip", 2), ApiJsonContext.Default.MidiTakeResult);
        using RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.Created, answer, "application/json");
        using HttpClient http = new(handler, false) { BaseAddress = new Uri("http://example.test/") };
        using PlaybackService playback = new(host, http, TimeProvider.System);
        SessionActions actions = new()
        {
            CanEdit = true,
            Midi = new MidiActions
            {
                Save = async (transfer, id, track, take) =>
                {
                    MidiTakeResult result = await transfer.SaveAsync(id, track, take);
                    return new MidiImportOutcome(EditResult.Applied(true, [result.Clip]), null);
                },
            },
        };
        Dictionary<string, object?> parameters = new()
        {
            ["Track"] = TrackId.From("keys"),
            ["Document"] = project,
            ["Actions"] = actions,
        };
        RenderedMarkup view = await RenderedMarkup.StartAsync<MidiKeyboard>(parameters, services =>
        {
            services.AddSingleton(playback);
            services.AddSingleton<IAuditionSink>(input);
            services.AddSingleton(new MidiAccess(() => Task.FromResult<IMidiPorts>(input)));
            services.AddSingleton<IMidiTransfer>(new MidiTransfer(http));
            SessionServices.Add(services, http);
        });
        try
        {
            Assert.Null(input.Receive);
            await view.RaiseOnAsync("MIDI input", "onclick", new MouseEventArgs());
            await view.RaiseOnAsync("List MIDI inputs", "onclick", new MouseEventArgs());
            await view.RaiseOnAsync("Listen to Keys", "onclick", new MouseEventArgs());
            if (stop == "count")
            {
                await view.RaiseOnAsync("Count in two bars", "onclick", new MouseEventArgs());
                HostStatus playing = new(TransportState.Playing, 48000, 48000, 1, 0, null, 10, 0, 0.5, 0, default, []);
                await view.RunAsync(() => host.Report(playing));
                Assert.Contains("Stop playback or turn off count-in.", view.Values("title"));
                int renders = view.Batches;
                int titles = view.Values("title").Length;
                await view.RunAsync(() => host.Report(playing with { Position = 50000 }));
                Assert.Equal(renders, view.Batches);
                await view.RunAsync(() => host.Report(playing with { State = TransportState.Paused, Position = 0 }));
                Assert.Contains("Record MIDI", view.Values("title").Skip(titles));
            }
            await view.RaiseOnAsync("Record MIDI", "onclick", new MouseEventArgs());
            Assert.Contains(stop == "count" ? "count 2 pass 1" : "play", host.Calls);
            await view.RunAsync(() =>
            {
                host.Report(new HostStatus(TransportState.Playing, 48000, 48000, 1, 0, null, 10, 0, 0.5, 0, default, []));
                if (stop == "count")
                {
                    host.Report(new WorkletStats(96000, 2048, 2000, 0, 0, true, 0));
                    Assert.Equal(0, playback.Position);
                    input.Receive!(144, 40, 90, 0);
                    host.Report(new WorkletStats(-6000, 2048, 2000, 0, 0, true, 0, Pass: 1));
                    Assert.Equal(0, playback.Position);
                    input.Receive(144, 42, 97, 0);
                }
                host.Report(new WorkletStats(12000, 2048, 2000, 0, 0, true, 0, Pass: stop == "count" ? 1 : 0));
                if (stop == "count")
                {
                    input.Receive!(144, 45, 90, 0.5);
                }
                input.Receive!(144, 60, 91, 0);
                input.Receive(144, 67, 89, 0);
                input.Receive(176, 64, 127, 0);
                host.Report(new WorkletStats(36000, 2048, 2000, 0, 0, true, 0, Pass: stop == "count" ? 1 : 0));
            });
            if (stop == "button")
            {
                await view.RaiseOnAsync("Stop MIDI recording and save take", "onclick", new MouseEventArgs());
            }
            else
            {
                await view.RunAsync(stop == "device" ? input.Disconnect! : playback.Stop);
            }
            await view.RunAsync(playback.Stop);
            SentRequest request = Assert.Single(handler.Requests);
            Assert.Equal("/api/projects/song/tracks/keys/midi/takes", request.Path);
            MidiTake saved = JsonSerializer.Deserialize(request.Body, ApiJsonContext.Default.MidiTake)!;
            Assert.Equal([60, 67], saved.Notes.Select(note => note.Pitch));
            Assert.Equal([127, 0], saved.ControlChanges.Select(change => change.Value));
            Assert.Equal(2, saved.Length);
        }
        finally
        {
            await view.DisposeServicesAsync();
        }
    }

    private sealed class Keyboard : IMidiPorts, IAuditionSink
    {
        public IReadOnlyList<string> Names => ["Keys"];

        public string? Unavailable => null;

        public Action<int, int, int, double>? Receive { get; private set; }

        public Action? Disconnect { get; private set; }

        public Task ListenAsync(int index, Action<int, int, int, double> receive, Action disconnect)
        {
            Receive = receive;
            Disconnect = disconnect;
            return Task.CompletedTask;
        }

        public Task NoteOnAsync(TrackId track, int pitch, int velocity) => Task.CompletedTask;

        public Task NoteOffAsync(TrackId track, int pitch) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
