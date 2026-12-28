using System.Runtime.InteropServices;
using Hexa.NET.MiniAudio;

namespace AudioLab.Devices.Tests;

/// <summary>Verifies native callback lifetime and short-message decoding without opening hardware.</summary>
public sealed class NativeDeviceTests
{
    /// <summary>Native stop drains callbacks and a thrown edit produces a dropout instead of escaping to native code.</summary>
    [Fact]
    public void NullBackendStopsAndResumesWithContinuousFrames()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            return;
        }

        MiniAudioDevice backend = new(MaBackend.Null);
        AudioStreamOptions options = new()
        {
            InputDeviceId = backend.Devices().Single(info => info.InputChannels > 0).Id,
            OutputDeviceId = backend.Devices().Single(info => info.OutputChannels > 0).Id,
            SampleRate = 48000,
            InputChannels = 2,
            OutputChannels = 2,
            BufferFrames = 128
        };
        long next = 0;
        bool invalid = false;
        using IAudioStream stream = backend.Open(options, (input, output, frames, first) =>
        {
            invalid |= input.Length != frames * 2 || output.Length != frames * 2 || next != first;
            next += frames;
            if (first == 0)
            {
                throw new InvalidOperationException("Simulated callback fault.");
            }

            output.Clear();
        });
        for (int pass = 0; pass < 2; pass++)
        {
            long before = stream.Callbacks;
            stream.Start();
            Assert.True(SpinWait.SpinUntil(() => stream.Callbacks >= before + 3, TimeSpan.FromSeconds(5)));
            stream.Stop();
            Assert.False(invalid);
        }

        Assert.Equal(1, stream.Dropouts);
        stream.Dispose();
        Assert.Throws<ObjectDisposedException>(stream.Start);
    }

    /// <summary>WinMM timestamps use microseconds in the domain and unused bytes never leak into shorter messages.</summary>
    [Fact]
    public void WindowsMessagesPreserveTimeAndLength()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        TimeSpan time = TimeSpan.FromMilliseconds(42);
        Assert.Equal(new MidiShortMessage(42000, 0x92, 60, 100, 3), WindowsMidiInput.Decode(0x643C92, time));
        Assert.Equal(new MidiShortMessage(42000, 0xC0, 7, 0, 2), WindowsMidiInput.Decode(0xFF07C0, time));
        Assert.Equal(new MidiShortMessage(42000, 0xF8, 0, 0, 1), WindowsMidiInput.Decode(0xFFFFF8, time));
        Assert.Null(WindowsMidiInput.Decode(0xF0, time));
        Assert.Null(WindowsMidiInput.Decode(0x8090, time));
    }
}
