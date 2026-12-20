namespace AudioLab.Engine.Tests;

/// <summary>Admission under contention and when device evidence cannot be trusted, with no model or hardware dependency.</summary>
public sealed class SharedDeviceVramCoordinatorTests
{
    private static readonly VramRequest _speech = new("speech", "gpu0", 500);
    private static readonly VramRequest _music = new("music", "gpu0", 700);
    private static readonly TimeSpan _fresh = TimeSpan.FromMilliseconds(10);

    private readonly Clock _clock = new();

    private sealed class Clock : TimeProvider
    {
        public long Now { get; set; } = 100;

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Now;
    }

    private SharedDeviceVramCoordinator Coordinator(Func<string, VramReading?> read) =>
        new((device, _) => Task.FromResult(read(device)), _clock, _fresh);

    /// <summary>Neither a missing requirement nor an unidentified device can be approved by a positive reading.</summary>
    [Theory]
    [InlineData("music", "gpu0", 0)]
    [InlineData("music", "gpu0", -1)]
    [InlineData("music", "", 500)]
    [InlineData("", "gpu0", 500)]
    public async Task UnknownRequirementsNeverReachTheProbe(string model, string device, long bytes)
    {
        SharedDeviceVramCoordinator gate = Coordinator(_ => throw new InvalidOperationException());
        VramRequest request = new(model, device, bytes);
        await Assert.ThrowsAsync<VramRefusal>(() => gate.AcquireAsync(request, CancellationToken.None));
    }

    /// <summary>Unavailable, stale, mismatched, insufficient and contested measurements all refuse the request.</summary>
    [Theory]
    [InlineData(null, 500, true, 100)]
    [InlineData("gpu1", 500, true, 100)]
    [InlineData("gpu0", 500, true, 99)]
    [InlineData("gpu0", 500, true, 101)]
    [InlineData("gpu0", -1, true, 100)]
    [InlineData("gpu0", 499, true, 100)]
    [InlineData("gpu0", 500, false, 100)]
    [InlineData("gpu0", 500, null, 100)]
    public async Task BadEvidenceNeverAuthorizesALoad(string? device, long free, bool? idle, long timestamp)
    {
        SharedDeviceVramCoordinator gate = Coordinator(_ => device is null ? null : new VramReading(device, free, idle, timestamp));
        await Assert.ThrowsAsync<VramRefusal>(() => gate.AcquireAsync(_speech, CancellationToken.None));
    }

    /// <summary>Even a new sample can expire before the probe hands it back.</summary>
    [Fact]
    public async Task StaleResponsesReleaseTheReservationAndTheNextAttemptReadsAgain()
    {
        int calls = 0;
        SharedDeviceVramCoordinator gate = Coordinator(device =>
        {
            VramReading result = new(device, 500, true, _clock.Now);
            if (++calls == 1)
            {
                _clock.Now += 11;
            }
            return result;
        });
        await Assert.ThrowsAsync<VramRefusal>(() => gate.AcquireAsync(_speech, CancellationToken.None));
        using VramLease lease = await gate.AcquireAsync(_speech, CancellationToken.None);
        Assert.Equal(2, calls);
        Assert.Equal(_speech, lease.Request);
    }

    /// <summary>The loading model stays protected even after a new probe can see its actual allocation.</summary>
    [Fact]
    public async Task ContentionIsPerDeviceAndReleasingAnOlderLeaseNeverClearsANewerReservation()
    {
        SharedDeviceVramCoordinator gate = Coordinator(device => new VramReading(device, 700, true, _clock.Now));
        VramLease first = await gate.AcquireAsync(_speech, CancellationToken.None);
        await Assert.ThrowsAsync<VramRefusal>(() => gate.AcquireAsync(_music, CancellationToken.None));
        using VramLease other = await gate.AcquireAsync(_speech with { Device = "gpu1" }, CancellationToken.None);
        first.MarkLoaded();
        await Assert.ThrowsAsync<VramRefusal>(() => gate.AcquireAsync(_speech, CancellationToken.None));
        using VramLease second = await gate.AcquireAsync(_music, CancellationToken.None);
        first.Dispose();
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(first.MarkLoaded);
        await Assert.ThrowsAsync<VramRefusal>(() => gate.AcquireAsync(_speech, CancellationToken.None));
        second.MarkLoaded();
        using VramLease again = await gate.AcquireAsync(_speech, CancellationToken.None);
        Assert.Equal("gpu1", other.Request.Device);
        Assert.Equal(_speech, again.Request);
    }

    /// <summary>A probe in flight blocks another admission. Cancellation releases the device without waiting on a stuck probe.</summary>
    [Fact]
    public async Task CancellationDoesNotGrantOrLeakAnAdmission()
    {
        TaskCompletionSource<VramReading?> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SharedDeviceVramCoordinator gate = new((_, _) => pending.Task, _clock, _fresh);
        using CancellationTokenSource stop = new();
        Task<VramLease> load = gate.AcquireAsync(_speech, stop.Token);
        await Assert.ThrowsAsync<VramRefusal>(() => gate.AcquireAsync(_music, CancellationToken.None));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        pending.SetResult(new VramReading("gpu0", 700, true, _clock.Now));
        using VramLease again = await gate.AcquireAsync(_music, CancellationToken.None);
        Assert.Equal(_music, again.Request);
    }

    /// <summary>A failed probe is a refusal. The next request must supply its own verified capacity.</summary>
    [Fact]
    public async Task ProbeFailureDoesNotPermitOrBlockTheNextLoad()
    {
        int calls = 0;
        SharedDeviceVramCoordinator gate = Coordinator(device => ++calls == 1
            ? throw new IOException()
            : new VramReading(device, 700, true, _clock.Now));
        await Assert.ThrowsAsync<VramRefusal>(() => gate.AcquireAsync(_speech, CancellationToken.None));
        using VramLease retry = await gate.AcquireAsync(_music, CancellationToken.None);
        Assert.Equal(2, calls);
    }
}
