using System.Runtime.Versioning;
using NAudio.Midi;

namespace AudioLab.Devices;

/// <summary>Live Windows MIDI input through WinMM, with millisecond timestamps converted to microseconds.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsMidiInput : IMidiInput
{
    /// <inheritdoc/>
    public IReadOnlyList<MidiInputInfo> Inputs()
    {
        List<MidiInputInfo> inputs = [];
        int count = MidiIn.NumberOfDevices;
        for (int index = 0; index < count; index++)
        {
            MidiInCapabilities info = MidiIn.DeviceInfo(index);
            inputs.Add(new MidiInputInfo($"{index}:{info.Manufacturer}:{info.ProductId}:{info.ProductName}", info.ProductName));
        }

        return inputs;
    }

    /// <inheritdoc/>
    public IDisposable Open(string inputId, Action<MidiShortMessage> onMessage)
    {
        ArgumentNullException.ThrowIfNull(onMessage);
        IReadOnlyList<MidiInputInfo> inputs = Inputs();
        for (int index = 0; index < inputs.Count; index++)
        {
            if (inputs[index].Id == inputId)
            {
                return new Subscription(index, onMessage);
            }
        }

        throw new ArgumentException("The selected MIDI input is unavailable.", nameof(inputId));
    }

    /// <summary>Unpacks short messages, excluding SysEx and undefined status bytes.</summary>
    internal static MidiShortMessage? Decode(int packed, TimeSpan timestamp)
    {
        byte status = (byte)packed;
        int length = status switch
        {
            >= 0x80 and < 0xC0 or >= 0xE0 and < 0xF0 or 0xF2 => 3,
            >= 0xC0 and < 0xE0 or 0xF1 or 0xF3 => 2,
            0xF6 or 0xF8 or 0xFA or 0xFB or 0xFC or 0xFE or 0xFF => 1,
            _ => 0
        };
        byte first = length > 1 ? (byte)(packed >> 8) : (byte)0;
        byte second = length > 2 ? (byte)(packed >> 16) : (byte)0;
        return length == 0 || first > 127 || second > 127
            ? null
            : new MidiShortMessage(timestamp.Ticks / TimeSpan.TicksPerMicrosecond, status, first, second, length);
    }

    private sealed class Subscription : IDisposable
    {
        private readonly MidiIn _input;
        private readonly Action<MidiShortMessage> _onMessage;

        internal Subscription(int index, Action<MidiShortMessage> onMessage)
        {
            _onMessage = onMessage;
            _input = new MidiIn(index);
            try
            {
                _input.MessageReceived += Receive;
                _input.Start();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Receive(object? sender, MidiInMessageEventArgs args)
        {
            if (Decode(args.RawMessage, args.Timestamp) is MidiShortMessage message)
            {
                _onMessage(message);
            }
        }

        public void Dispose()
        {
            _input.MessageReceived -= Receive;
            _input.Dispose();
        }
    }
}
