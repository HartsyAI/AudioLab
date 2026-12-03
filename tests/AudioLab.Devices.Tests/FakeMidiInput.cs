namespace AudioLab.Devices.Tests;

/// <summary>A MIDI input the test sends messages through, so no hardware is needed.</summary>
internal sealed class FakeMidiInput : IMidiInput
{
    private readonly IReadOnlyList<MidiInputInfo> _inputs;
    private readonly List<Connection> _connections = [];

    public FakeMidiInput(params MidiInputInfo[] inputs)
    {
        _inputs = inputs;
    }

    public IReadOnlyList<MidiInputInfo> Inputs() => _inputs;

    public IDisposable Open(string inputId, Action<MidiShortMessage> onMessage)
    {
        ArgumentNullException.ThrowIfNull(onMessage);
        bool known = false;
        foreach (MidiInputInfo input in _inputs)
        {
            known |= input.Id == inputId;
        }

        if (!known)
        {
            throw new ArgumentException($"No MIDI input has the id {inputId}.", nameof(inputId));
        }

        Connection connection = new(this, onMessage);
        _connections.Add(connection);
        return connection;
    }

    /// <summary>Delivers a message to every open connection, as the device would.</summary>
    public void Send(MidiShortMessage message)
    {
        foreach (Connection connection in _connections.ToArray())
        {
            connection.Deliver(message);
        }
    }

    private void Remove(Connection connection) => _connections.Remove(connection);

    private sealed class Connection(FakeMidiInput owner, Action<MidiShortMessage> onMessage) : IDisposable
    {
        private bool _open = true;

        public void Deliver(MidiShortMessage message)
        {
            if (_open)
            {
                onMessage(message);
            }
        }

        public void Dispose()
        {
            _open = false;
            owner.Remove(this);
        }
    }
}
