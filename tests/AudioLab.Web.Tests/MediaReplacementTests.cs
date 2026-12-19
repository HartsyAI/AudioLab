using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Web.Media;
using AudioLab.Web.Services;

namespace AudioLab.Web.Tests;

/// <summary>The replacement confirmation binds one library file to the selected audio clip.</summary>
public sealed class MediaReplacementTests
{
    /// <summary>The choice is unavailable for stale selections, a missing file, MIDI or an unchanged source.</summary>
    [Fact]
    public void ReplacementNeedsAnAudioClipAndADifferentFile()
    {
        AudioClip clip = Song.Audio("a", 2, 3);
        MidiClip midi = Song.Midi("notes", 0, 2);
        ProjectDocument document = Song.Empty().With(Song.NewTrack("one", 64, clip), Song.WithMidi("two", midi));
        MediaSummary file = Song.Media("new", "new.wav");
        MediaSummary source = Song.Media(clip.Media.Value, "old.wav");
        Assert.Null(MediaReplacement.Choose(document, null, [file], file.Id).Plan);
        Assert.Null(MediaReplacement.Choose(document, midi.Id, [file], file.Id).Plan);
        Assert.Null(MediaReplacement.Choose(document, clip.Id, [], file.Id).Plan);
        Assert.Null(MediaReplacement.Choose(document, clip.Id, [source], source.Id).Plan);
        MediaReplacement? plan = MediaReplacement.Choose(document, clip.Id, [file], file.Id).Plan;
        Assert.NotNull(plan);
        ProjectDocument moved = document.With(Song.NewTrack("one", 64, clip with { Start = 7 }));
        Assert.NotEqual(plan, MediaReplacement.Choose(moved, clip.Id, [file], file.Id).Plan);
    }

    /// <summary>A shorter file resets an impossible offset, shortens playback and clears the original lyrics.</summary>
    [Fact]
    public void ConfirmationDescribesOnlyTheAudioThatFits()
    {
        AudioClip clip = Song.Audio("a", 2, 8) with
        {
            Offset = 3,
            Meta = new ClipMeta { Lyrics = new ClipLyrics { Text = "la", Words = [] } },
        };
        MediaReplacement plan = new(Song.Empty().Id, clip, Song.Media("new", "new.wav", 1.25));
        Assert.Contains("play 1.25 s from offset 0 s", plan.Describe(), StringComparison.Ordinal);
        Assert.Contains("clears lyrics", plan.Describe(), StringComparison.Ordinal);
        Assert.Contains("new.wav", plan.Describe(), StringComparison.Ordinal);
    }

    /// <summary>One gesture sends the measured duration unchanged. Changing projects invalidates the confirmation.</summary>
    [Fact]
    public async Task SendsTheFileDurationAndTheSelectedClipOnce()
    {
        FakeProjectHub hub = new() { Reply = new CommandReply(true, true, 1, [], []) };
        CommandRegistry registry = CoreCommands.CreateRegistry();
        await using LiveProject live = new(new FakeHubFactory(hub), new CommandSender(registry));
        await live.OpenAsync("song");
        SessionEditor editor = new(live);
        MediaReplacement plan = new(Song.Empty().Id, Song.Audio("a", 2, 3), Song.Media("new", "new.wav", 7.1234567));
        Assert.False((await editor.ReplaceClipAsync(plan with { Project = ProjectId.From("other") })).Succeeded);
        Assert.True((await editor.ReplaceClipAsync(plan)).Succeeded);
        (string name, string json, string? gesture) = Assert.Single(hub.Sent);
        Assert.NotNull(gesture);
        ReplaceClipMedia sent = Assert.IsType<ReplaceClipMedia>(registry.Parse(name, json).Command);
        Assert.Equal(plan.Clip.Id, sent.Clip);
        Assert.Equal(plan.File.Id, sent.Media.Value);
        Assert.Equal(plan.File.Duration, sent.Duration);
    }
}
