namespace AudioLab.Devices.Tests;

/// <summary>A MIDI input the test sends messages through, so no hardware is needed.</summary>
/// <param name="inputs">The inputs the device offers.</param>
internal sealed class FakeMidiInput(params MidiInputInfo[] inputs) : IMidiInput
{
    private readonly List<Connection> _connections = [];

    public IReadOnlyList<MidiInputInfo> Inputs() => inputs;

    public IDisposable Open(string inputId, Action<MidiShortMessage> onMessage)
    {
        ArgumentNullException.ThrowIfNull(onMessage);
        bool known = false;
        foreach (MidiInputInfo input in inputs)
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
    /// <param name="message">The message the device received.</param>
    public void Send(MidiShortMessage message)
    {
        foreach (Connection connection in _connections.ToArray())
        {
            connection.Deliver(message);
        }
    }

    private void Remove(Connection connection) => _connections.Remove(connection);

    /// <summary>One open connection; disposing it removes it from the input.</summary>
    /// <param name="owner">The input that opened the connection.</param>
    /// <param name="onMessage">The handler the connection delivers to.</param>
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
