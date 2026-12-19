using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Web.Tests;

/// <summary>The clip editor follows the selected clip and sends each property as an independent edit.</summary>
public sealed class ClipEditorTests
{
    /// <summary>Moving to another clip replaces the entire editor. Losing that clip stops editing.</summary>
    [Fact]
    public async Task SelectionOwnsTheInspector()
    {
        AudioClip audio = Song.Audio("a", 1, 3);
        MidiClip midi = Song.Midi("m", 2, 1);
        Track first = Song.NewTrack("t", 64, audio);
        Track second = Song.WithMidi("u", midi);
        SessionSelection selection = new();
        selection.SelectClip(first.Id, audio.Id);
        Dictionary<string, object?> parameters = new()
        {
            ["Document"] = Song.Empty().With(first, second),
            ["Actions"] = SessionActions.ReadOnly("Joining."),
        };
        using HttpClient http = new() { BaseAddress = new Uri("http://example.test/") };
        RenderedMarkup render = await RenderedMarkup.StartAsync<ClipEditorPanel>(parameters, services =>
        {
            services.AddSingleton(selection);
            SessionServices.Add(services, http);
        });
        try
        {
            Assert.Equal(1, render.Made(typeof(ClipInspector)));
            Assert.Equal(1, render.Made(typeof(Knob)));
            Assert.True(render.TitleOfElementNamed("Trim start", "Joining."));
            await render.RunAsync(() => selection.SelectClip(second.Id, midi.Id));
            Assert.Equal(2, render.Made(typeof(ClipInspector)));
            Assert.Equal(1, render.Made(typeof(Knob)));
            Assert.True(render.TitleOfElementNamed("Set MIDI length", "Joining."));
            parameters["Document"] = Song.Empty().With(first);
            await render.RenderAgainAsync(parameters);
            Assert.Contains(typeof(EmptyState), render.Drawn);
        }
        finally
        {
            render.TakeDown();
            await render.DisposeServicesAsync();
        }
    }

    /// <summary>A fade edit must leave the other edge unchanged, including after a concurrent edit.</summary>
    [Theory]
    [InlineData(ClipEdge.Start)]
    [InlineData(ClipEdge.End)]
    public async Task FadeWritesOnlyTheRequestedEdge(ClipEdge edge)
    {
        FakeProjectHub hub = new() { Reply = new CommandReply(true, true, 1, [], []) };
        CommandRegistry registry = CoreCommands.CreateRegistry();
        await using LiveProject live = new(new FakeHubFactory(hub), new CommandSender(registry));
        await live.OpenAsync("song");
        ClipEditorActions actions = ClipEditorActions.For(live, new SessionEditor(live), new MidiEditor(live));
        ClipId clip = Song.Audio("a", 0, 3).Id;
        Assert.True((await actions.Fade(clip, edge, 0.125)).Succeeded);
        (string name, string json, string? _) = Assert.Single(hub.Sent);
        SetClipFades sent = Assert.IsType<SetClipFades>(registry.Parse(name, json).Command);
        Assert.Equal(clip, sent.Clip);
        Assert.Equal(0.125, edge == ClipEdge.Start ? sent.FadeIn : sent.FadeOut);
        Assert.Null(edge == ClipEdge.Start ? sent.FadeOut : sent.FadeIn);
    }

    /// <summary>Spot takes an exact time on the same track, trim uses an absolute edge, MIDI length is a duration.</summary>
    [Fact]
    public async Task TimesKeepTheirUnitsAndTargets()
    {
        FakeProjectHub hub = new() { Reply = new CommandReply(true, true, 1, [], []) };
        CommandRegistry registry = CoreCommands.CreateRegistry();
        await using LiveProject live = new(new FakeHubFactory(hub), new CommandSender(registry));
        await live.OpenAsync("song");
        ClipEditorActions actions = ClipEditorActions.For(live, new SessionEditor(live), new MidiEditor(live));
        ClipId clip = Song.Audio("a", 2, 3).Id;
        ClipId midi = Song.Midi("m", 1, 2).Id;
        await actions.Spot(clip, 2.113);
        await actions.Trim(clip, ClipEdge.End, 4.1);
        await actions.Length(midi, 1.25);
        Assert.Equal(3, hub.Sent.Count);
        Command?[] commands = [.. hub.Sent.Select(item => registry.Parse(item.Command, item.Json).Command)];
        Assert.True(commands[0] is MoveClip { Start: 2.113, Track: null } move && move.Clip == clip);
        Assert.NotNull(hub.Sent[0].Gesture);
        Assert.True(commands[1] is TrimClip { Edge: ClipEdge.End, Time: 4.1 } trim && trim.Clip == clip);
        Assert.True(commands[2] is SetMidiClipLength { Length: 1.25 } length && length.Clip == midi);
    }
}
