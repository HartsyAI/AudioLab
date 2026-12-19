using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Web.Components;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Web.Tests;

/// <summary>The Score tab sends a single, reversible command for each explicit edit.</summary>
public sealed class ScoreActionsTests
{
    /// <summary>Changing a label must not resubmit notation, and changing notation retains render metadata.</summary>
    [Fact]
    public async Task SavePreservesTheSourceAndUsesTheLabelCommandOnlyForARename()
    {
        FakeProjectHub hub = new() { Reply = new CommandReply(true, true, 1, [], []) };
        CommandRegistry registry = CoreCommands.CreateRegistry();
        await using LiveProject live = new(new FakeHubFactory(hub), new CommandSender(registry));
        await live.OpenAsync("song");
        ScoreActions actions = ScoreActions.For(live);
        ScoreMeta score = new() { Abc = "K:C\nC", Style = "jazz", Model = "model", Created = 5, Seed = 8, Source = "rendered" };
        AudioClip clip = Song.Audio("a", 1, 3) with { Meta = new ClipMeta { Score = score } };
        Assert.True((await actions.Save(clip, score.Abc, "Intro")).Succeeded);
        Assert.True((await actions.Save(clip, "K:G\nG", "Verse")).Succeeded);
        Assert.True((await actions.Clear(clip.Id)).Succeeded);

        Assert.Equal(3, hub.Sent.Count);
        (string name, string json, string? _) = hub.Sent[0];
        SetScoreLabel rename = Assert.IsType<SetScoreLabel>(registry.Parse(name, json).Command);
        Assert.Equal((clip.Id, "Intro"), (rename.Clip, rename.Label));
        (name, json, _) = hub.Sent[1];
        SetClipScore edit = Assert.IsType<SetClipScore>(registry.Parse(name, json).Command);
        Assert.Equal((clip.Id, "K:G\nG", "Verse"), (edit.Clip, edit.Abc, edit.Label));
        Assert.Equal((score.Style, score.Model, score.Created, score.Seed, score.Source),
            (edit.Style, edit.Model, edit.Created, edit.Seed, edit.Source));
        (name, json, _) = hub.Sent[2];
        Assert.Equal(clip.Id, Assert.IsType<ClearClipScore>(registry.Parse(name, json).Command).Clip);
    }

    /// <summary>A remote edit cannot silently overwrite a draft or transfer it to another audio clip.</summary>
    [Fact]
    public async Task DraftConflictIsScopedToOneSelection()
    {
        AudioClip clip = Song.Audio("a", 0, 1);
        AudioClip other = Song.Audio("b", 1, 1);
        Track track = Song.NewTrack("t", 64, clip, other);
        SessionSelection selection = new();
        selection.SelectClip(track.Id, clip.Id);
        Dictionary<string, object?> parameters = new()
        {
            ["Document"] = Song.Empty().With(track),
            ["Actions"] = new SessionActions { CanEdit = true },
        };
        using HttpClient http = new() { BaseAddress = new Uri("http://example.test/") };
        RenderedMarkup render = await RenderedMarkup.StartAsync<ScorePanel>(parameters, services =>
        {
            services.AddSingleton(selection);
            SessionServices.Add(services, http);
        });
        try
        {
            await render.RaiseAsync("oninput", new ChangeEventArgs { Value = "Intro" });
            AudioClip remote = clip with { Meta = new ClipMeta { Score = new ScoreMeta { Abc = "K:D" } } };
            parameters["Document"] = Song.Empty().With(Song.NewTrack("t", 64, remote, other));
            await render.RenderAgainAsync(parameters);
            Assert.Contains(render.Texts, text => text.Contains("changed elsewhere", StringComparison.Ordinal));
            await render.RunAsync(() => selection.SelectClip(track.Id, other.Id));
            Assert.Contains("No score attached.", render.Texts);
            await render.RunAsync(selection.Clear);
            Assert.Contains(typeof(EmptyState), render.Drawn);
        }
        finally
        {
            render.TakeDown();
            await render.DisposeServicesAsync();
        }
    }
}
