using System.Diagnostics;
using AudioLab.Audio.Tests.Support;
using AudioLab.Core.Model;
using AudioLab.Server.Decoding;

namespace AudioLab.Server.Tests;

/// <summary>Stands in for the ffmpeg process. Each mode is one way a decode can end: a valid WAV, an error with no output, a WAV
/// that is not one, an error with a large stderr, or a process that never exits until it is killed. <see
/// cref="Mode.HangProcess"/> starts a real child process, so a test can check that the kill really ended it. Every
/// start and kill is counted.</summary>
internal sealed class FakeDecoderLauncher : IDecoderLauncher
{
    public enum Mode
    {
        Succeed,
        Fail,
        InvalidWav,
        NoisyStderr,
        Hang,
        HangProcess,
        HangHoldingPipes,
    }

    // A child process that keeps running for longer than any test waits, so only a kill ends it. Each system has a command for that.
    private static readonly string _longRunningFile = OperatingSystem.IsWindows() ? "ping.exe" : "sleep";
    private static readonly string _longRunningArguments = OperatingSystem.IsWindows() ? "-n 300 127.0.0.1" : "300";

    public Mode Behaviour { get; set; } = Mode.Succeed;

    /// <summary>What a <see cref="Mode.Fail"/> process writes to its error output.</summary>
    public string FailStderr { get; set; } = string.Empty;

    /// <summary>The two pipes of the last <see cref="Mode.HangHoldingPipes"/> process, error output first.</summary>
    public IReadOnlyList<HeldPipe> Pipes { get; private set; } = [];

    public int Starts { get; private set; }

    public int Kills { get; private set; }

    public IReadOnlyList<string> LastArguments { get; private set; } = [];

    public List<IReadOnlyList<string>> Calls { get; } = [];

    public int? SpawnedProcessId { get; private set; }

    public IDecoderProcess Start(string fileName, IReadOnlyList<string> arguments, string workingDirectory)
    {
        // Two users' decodes start in parallel, so the record of the calls is written under a lock.
        lock (Calls)
        {
            Calls.Add(arguments);
            LastArguments = arguments;
            Starts++;
        }
        // ffmpeg is given the output path as its last argument, so the fake writes there the way ffmpeg would.
        string output = arguments[^1];
        return Behaviour switch
        {
            Mode.Succeed => Succeeded(output),
            Mode.Fail => new FakeProcess(this, exited: true, exitCode: 1, stderr: FailStderr),
            Mode.HangHoldingPipes => HoldingPipes(),
            Mode.InvalidWav => WritesNotWav(output),
            Mode.NoisyStderr => new FakeProcess(this, exited: true, exitCode: 1, stderr: new string('e', 200 * 1024)),
            Mode.Hang => new FakeProcess(this, exited: false, exitCode: 0),
            _ => StartRealProcess(),
        };
    }

    private static FakeProcess Succeeded(string output)
    {
        File.WriteAllBytes(output, TestWav.Build(SampleEncoding.Pcm16, 2, 48000, 24000));
        return new FakeProcess(null, exited: true, exitCode: 0);
    }

    private static FakeProcess WritesNotWav(string output)
    {
        File.WriteAllBytes(output, "exit code zero, but this is not a RIFF file at all"u8.ToArray());
        return new FakeProcess(null, exited: true, exitCode: 0);
    }

    // Pipes whose reads stay pending until the kill closes them, as a real process's pipes do.
    private FakeProcess HoldingPipes()
    {
        HeldPipe stderr = new();
        HeldPipe stdout = new();
        Pipes = [stderr, stdout];
        return new FakeProcess(this, stderr, stdout);
    }

    private RealProcess StartRealProcess()
    {
        Process process = Process.Start(new ProcessStartInfo(_longRunningFile, _longRunningArguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("The test process did not start.");
        SpawnedProcessId = process.Id;
        return new RealProcess(this, process);
    }

    private sealed class FakeProcess : IDecoderProcess
    {
        private readonly FakeDecoderLauncher? _owner;
        private readonly TaskCompletionSource _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FakeProcess(FakeDecoderLauncher? owner, bool exited, int exitCode, string stderr = "")
        {
            _owner = owner;
            HasExited = exited;
            ExitCode = exitCode;
            StandardError = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(stderr));
            StandardOutput = new MemoryStream();
            if (exited)
            {
                _exit.TrySetResult();
            }
        }

        public FakeProcess(FakeDecoderLauncher owner, HeldPipe stderr, HeldPipe stdout)
        {
            _owner = owner;
            StandardError = stderr;
            StandardOutput = stdout;
        }

        public bool HasExited { get; private set; }

        public int ExitCode { get; private set; }

        public Stream StandardError { get; }

        public Stream StandardOutput { get; }

        public Task WaitForExitAsync(CancellationToken cancellationToken) => _exit.Task.WaitAsync(cancellationToken);

        public bool KillTree()
        {
            if (_owner is not null)
            {
                _owner.Kills++;
            }
            HasExited = true;
            ExitCode = -1;
            (StandardError as HeldPipe)?.Release();
            (StandardOutput as HeldPipe)?.Release();
            _exit.TrySetResult();
            return true;
        }

        public void Dispose()
        {
            StandardError.Dispose();
            StandardOutput.Dispose();
        }
    }

    private sealed class RealProcess(FakeDecoderLauncher owner, Process process) : IDecoderProcess
    {
        public bool HasExited => process.HasExited;

        public int ExitCode => process.ExitCode;

        public Stream StandardError => process.StandardError.BaseStream;

        public Stream StandardOutput => process.StandardOutput.BaseStream;

        public Task WaitForExitAsync(CancellationToken cancellationToken) => process.WaitForExitAsync(cancellationToken);

        public bool KillTree()
        {
            owner.Kills++;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // It exited between the check and the kill, which is what a kill is for.
            }
            return true;
        }

        public void Dispose() => process.Dispose();
    }

    /// <summary>A pipe that reads nothing until it is released, and records whether it was disposed while a read was still pending.</summary>
    internal sealed class HeldPipe : Stream
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _pending;

        public bool Disposed { get; private set; }

        public bool ReadPendingAtDispose { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public void Release() => _released.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _pending);
            try
            {
                await _released.Task;
                return 0;
            }
            finally
            {
                Interlocked.Decrement(ref _pending);
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            ReadPendingAtDispose |= Volatile.Read(ref _pending) > 0;
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
