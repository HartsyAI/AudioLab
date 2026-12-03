namespace AudioLab.Devices.Tests;

/// <summary>The MIDI seam on a fake input: timestamped short messages, delivery until disposal, and refusal of an unknown input.</summary>
public sealed class MidiInputTests
{
    /// <summary>Messages arrive with their timestamps, and none arrive after the connection is disposed.</summary>
    [Fact]
    public void MessagesArriveWithTheirTimestampsUntilTheConnectionIsDisposed()
    {
        FakeMidiInput midi = new(new MidiInputInfo("kbd", "Keyboard"));
        List<MidiShortMessage> received = [];
        IDisposable connection = midi.Open("kbd", received.Add);

        midi.Send(new MidiShortMessage(1_000, 0x90, 60, 100, 3));
        midi.Send(new MidiShortMessage(2_500, 0xC0, 5, 0, 2));
        connection.Dispose();
        midi.Send(new MidiShortMessage(3_000, 0x80, 60, 0, 3));

        MidiShortMessage[] expected =
        [
            new MidiShortMessage(1_000, 0x90, 60, 100, 3),
            new MidiShortMessage(2_500, 0xC0, 5, 0, 2),
        ];
        Assert.Equal(expected, received);
    }

    /// <summary>Opening an input the platform does not offer is refused.</summary>
    [Fact]
    public void AnUnknownInputIsRefused()
    {
        FakeMidiInput midi = new(new MidiInputInfo("kbd", "Keyboard"));

        Assert.Throws<ArgumentException>(() => midi.Open("missing", _ => { }));
    }

    /// <summary>The inputs come back in the order the platform gives them.</summary>
    [Fact]
    public void TheInputsAreListedInThePlatformsOrder()
    {
        FakeMidiInput midi = new(new MidiInputInfo("a", "First"), new MidiInputInfo("b", "Second"));

        MidiInputInfo[] expected = [new MidiInputInfo("a", "First"), new MidiInputInfo("b", "Second")];
        Assert.Equal(expected, midi.Inputs());
    }
}
