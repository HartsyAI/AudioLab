using System.IO.Pipelines;
using System.Text.Json;
using AudioLab.Core.Api;

namespace AudioLab.Server.Tests;

public sealed class ChildLifetimeTests
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(10);

    [Fact]
    public void ReadinessMatchesTheSingleLineExpectedByTheExtension()
    {
        ChildReady ready = new(5289);
        string line = JsonSerializer.Serialize(ready, ApiJsonContext.Default.ChildReady);
        Assert.Equal("""{"audioLabPort":5289}""", line);
        Assert.Equal(ready, JsonSerializer.Deserialize(line, ApiJsonContext.Default.ChildReady));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingOrSignallingThePipeRequestsShutdownOnce(bool signal)
    {
        Pipe pipe = new();
        await using Stream input = pipe.Reader.AsStream();
        int calls = 0;
        Task watch = ChildLifetime.WatchAsync(input, () => Interlocked.Increment(ref calls), CancellationToken.None);
        Assert.False(watch.IsCompleted);
        if (signal)
        {
            await pipe.Writer.WriteAsync(new byte[] { 1 });
        }
        await pipe.Writer.CompleteAsync();
        await watch.WaitAsync(_limit);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task BrokenPipeRequestsShutdown()
    {
        Pipe pipe = new();
        await using Stream input = pipe.Reader.AsStream();
        int calls = 0;
        Task watch = ChildLifetime.WatchAsync(input, () => Interlocked.Increment(ref calls), CancellationToken.None);
        await pipe.Writer.CompleteAsync(new IOException("Writer disappeared."));
        await watch.WaitAsync(_limit);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task NormalShutdownDoesNotWaitForTheParentToExit()
    {
        Pipe pipe = new();
        await using Stream input = pipe.Reader.AsStream(leaveOpen: true);
        using CancellationTokenSource stop = new();
        int calls = 0;
        Task watch = ChildLifetime.WatchAsync(input, () => Interlocked.Increment(ref calls), stop.Token);
        try
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch.WaitAsync(_limit));
            Assert.Equal(0, calls);
        }
        finally
        {
            await pipe.Writer.CompleteAsync();
        }
    }
}
