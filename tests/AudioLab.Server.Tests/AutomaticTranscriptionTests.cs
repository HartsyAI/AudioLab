using AudioLab.Core.Model;
using AudioLab.Core.Transcription;
using AudioLab.Server.Media;
using AudioLab.Server.Transcription;
using Microsoft.Extensions.Logging.Abstractions;
using static AudioLab.Server.Tests.TranscriptionTestSupport;

namespace AudioLab.Server.Tests;

public sealed class AutomaticTranscriptionTests
{
    [Fact]
    public async Task WaitingFilesKeepUploadOrderAcrossRestartAndAnExplicitStartCannotSkipTheQueue()
    {
        using TempFolder folder = new();
        await using TestStore store = TestStore.On(folder.Path);
        TranscriptionStore files = Files(store);
        FakeSpeechModel model = new();
        TranscriptionJobs CreateJobs() => new(files, store.Media, new FakeWindowSource(10), Registry(model),
            Options with { MaxQueuedPerUser = 1 }, store.Time, NullLogger<TranscriptionJobs>.Instance);

        TranscriptionJobs jobs = CreateJobs();
        MediaRecord first = await store.UploadAsync(Users.Alice, Wav());
        MediaRecord second = await store.UploadAsync(Users.Alice, Wav());
        MediaRecord third = await store.UploadAsync(Users.Alice, Wav());
        MediaRecord other = await store.UploadAsync(Users.Bob, Wav());
        await jobs.AddedAsync(first, None);
        await jobs.AddedAsync(second, None);
        await jobs.AddedAsync(third, None);
        await jobs.AddedAsync(other, None);
        Assert.Equal(TranscriptionState.Queued, await jobs.StateOfAsync(Users.Bob, other.Id, None));
        Assert.Equal(TranscriptionState.Waiting, await jobs.StateOfAsync(Users.Alice, second.Id, None));
        Assert.Equal(TranscriptionState.Waiting, await jobs.StateOfAsync(Users.Alice, third.Id, None));
        await Assert.ThrowsAsync<TranscriptionLimitException>(() => jobs.StartAsync(Users.Alice, third, None));
        await Assert.ThrowsAsync<MediaTranscriptionBusyException>(() => jobs.EnsureRemovableAsync(Users.Alice, second.Id, None));
        await jobs.CancelAsync(Users.Alice, first.Id, None);
        await jobs.CancelAsync(Users.Bob, other.Id, None);
        TranscriptionJobs recovered = CreateJobs();
        Assert.True(await recovered.StepAsync(None));
        Assert.Equal(TranscriptionState.Running, await recovered.StateOfAsync(Users.Alice, second.Id, None));
        Assert.Equal(TranscriptionState.Waiting, await recovered.StateOfAsync(Users.Alice, third.Id, None));
        Assert.True(await recovered.StepAsync(None));
        Assert.Equal(TranscriptionState.Done, await recovered.StateOfAsync(Users.Alice, second.Id, None));
        Assert.Equal(TranscriptionState.Waiting, await recovered.StateOfAsync(Users.Alice, third.Id, None));
        await recovered.CancelAsync(Users.Alice, third.Id, None);
        await recovered.EnsureRemovableAsync(Users.Alice, third.Id, None);
        await recovered.AddedAsync(third, None);
        Assert.Equal(TranscriptionState.Cancelled, await recovered.StateOfAsync(Users.Alice, third.Id, None));
        Assert.False(await recovered.StepAsync(None));
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task AutomaticPreferenceIsIndependentPerOwnerAndAnUnreadablePreferenceCannotEnableProcessing()
    {
        using TempFolder folder = new();
        await using TestStore store = TestStore.On(folder.Path);
        TranscriptionStore files = Files(store);
        await files.WriteAutomaticAsync(Users.Alice, new AutomaticTranscription(false), None);
        await files.WriteSpeechModelAsync(Users.Alice, SpeechModelCatalog.DefaultSpeechModel, None);
        TranscriptionStore reopened = Files(store);
        Assert.False(await reopened.AutomaticAsync(Users.Alice, None));
        Assert.True(await reopened.AutomaticAsync(Users.Bob, None));
        string path = Path.Combine(reopened.Paths.TranscriptsDirectory(Users.Alice), "automatic.json");
        await File.WriteAllTextAsync(path, "broken");
        Assert.False(await reopened.AutomaticAsync(Users.Alice, None));
        await reopened.WriteAutomaticAsync(Users.Alice, new AutomaticTranscription(true), None);
        Assert.Equal(SpeechModelCatalog.DefaultSpeechModel, await reopened.ReadSpeechModelAsync(Users.Alice, None));
    }
}
