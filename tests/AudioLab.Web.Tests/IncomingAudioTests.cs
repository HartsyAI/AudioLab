using AudioLab.Web.Interop;
using AudioLab.Web.Media;

namespace AudioLab.Web.Tests;

/// <summary>Checks that a browser offer can cause at most one upload.</summary>
public sealed class IncomingAudioTests
{
    /// <summary>A second click cannot start a second upload.</summary>
    [Fact]
    public async Task ConfirmationClaimsTheFileBeforeAwaitingTheUpload()
    {
        Transfer transfer = new();
        IncomingAudio offer = new(transfer, transfer, "https://studio.test");
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task import = offer.ImportAsync(_ => release.Task);
        Assert.False(offer.Pending);
        await offer.ImportAsync(_ => throw new InvalidOperationException());
        offer.Cancel();
        Assert.Empty(transfer.Replies);
        release.SetResult();
        await import;
        Assert.Equal(["imported"], transfer.Replies);
        Assert.Equal(1, transfer.Claims);
    }

    /// <summary>Offers stop being usable when cancelled or expired.</summary>
    [Fact]
    public async Task CancelAndExpiryNeverUpload()
    {
        Transfer transfer = new();
        IncomingAudio offer = new(transfer, transfer, "https://studio.test");
        offer.Cancel();
        await offer.ImportAsync(_ => throw new InvalidOperationException());
        Assert.Equal(["cancelled"], transfer.Replies);
        Assert.Equal(0, transfer.Claims);
        transfer.Expired = true;
        IncomingAudio expired = new(transfer, transfer, "https://studio.test");
        await expired.ImportAsync(_ => throw new InvalidOperationException());
        Assert.Equal(1, transfer.Claims);
    }

    /// <summary>Failure releases the file and reports a single result.</summary>
    [Fact]
    public async Task FailedPlacementReleasesTheFileWithoutReplayingTheUpload()
    {
        Transfer transfer = new();
        IncomingAudio offer = new(transfer, transfer, "https://studio.test");
        await Assert.ThrowsAsync<IOException>(() => offer.ImportAsync(_ => throw new IOException()));
        await offer.ImportAsync(_ => throw new InvalidOperationException());
        Assert.Equal(["failed"], transfer.Replies);
    }

    private sealed class Transfer : IAudioHandoff, IUploadSource
    {
        public string Name => "source.wav";

        public long Length => 100;

        public List<string> Replies { get; } = [];

        public int Claims { get; private set; }

        public bool Expired { get; set; }

        public void Listen() => throw new NotSupportedException();

        public string Source() => "https://studio.test";

        public bool Take()
        {
            Claims++;
            return !Expired;
        }

        public void Finish(string status) => Replies.Add(status);

        public Stream Open() => throw new NotSupportedException();
    }
}
