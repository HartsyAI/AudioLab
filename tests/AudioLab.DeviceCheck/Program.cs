using System.Runtime.Versioning;
using AudioLab.Devices;

namespace AudioLab.DeviceCheck;

/// <summary>Local device inventory and opt-in physical loopback check.</summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
        {
            Console.Error.WriteLine("Run this probe on Windows x64.");
            return 2;
        }

        try
        {
            return Run(args);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 2;
        }
    }

    [SupportedOSPlatform("windows")]
    private static int Run(string[] args)
    {
        if (args is [] or ["list"])
        {
            foreach (AudioDeviceInfo endpoint in new MiniAudioDevice().Devices())
            {
                string kind = endpoint.InputChannels > 0 ? "Input" : "Output";
                Console.WriteLine($"{kind} {endpoint.Name}  {endpoint.Id}");
            }

            foreach (string driver in AsioAudioDevice.Drivers())
            {
                Console.WriteLine($"ASIO {driver}");
            }

            foreach (MidiInputInfo input in new WindowsMidiInput().Inputs())
            {
                Console.WriteLine($"MIDI {input.Name}  {input.Id}");
            }

            return 0;
        }

        IAudioDevice device;
        string inputId;
        string outputId;
        if (args is ["wasapi", string capture, string playback, _, "--emit"])
        {
            device = new MiniAudioDevice();
            inputId = capture;
            outputId = playback;
        }
        else if (args is ["asio", string name, _, "--emit"] && AsioAudioDevice.Drivers().Contains(name))
        {
            device = new AsioAudioDevice(name);
            inputId = outputId = name;
        }
        else
        {
            Console.Error.WriteLine("Use list, wasapi INPUT_ID OUTPUT_ID FRAMES --emit or asio DRIVER FRAMES --emit.");
            return 2;
        }

        AudioStreamOptions options = new()
        {
            InputDeviceId = inputId,
            OutputDeviceId = outputId,
            SampleRate = LoopbackProbe.Rate,
            BufferFrames = int.Parse(args[^2], System.Globalization.CultureInfo.InvariantCulture),
            InputChannels = 2,
            OutputChannels = 2,
            Exclusive = true
        };
        LoopbackProbe probe = new();
        using IAudioStream stream = device.Open(options, probe.Process);
        Console.WriteLine($"Exclusive, {options.SampleRate} Hz, requested {options.BufferFrames} frames. {outputId} to {inputId}");
        stream.Start();
        try
        {
            Thread.Sleep(TimeSpan.FromSeconds(5));
        }
        finally
        {
            stream.Stop();
        }

        int[] frames = probe.Delays(stream.Dropouts);
        Console.WriteLine($"{stream.Callbacks} callbacks, {stream.Dropouts} reported dropouts.");
        if (frames.Length == 0)
        {
            Console.Error.WriteLine("No reliable measurement. Check channel 1, levels, clipping and stream continuity.");
            return 2;
        }

        double worst = frames.Max() * 1000.0 / options.SampleRate;
        Console.WriteLine($"Return delays in frames: {string.Join(", ", frames)}. Maximum {worst:F3} ms.");
        return worst <= 12 ? 0 : 1;
    }
}
