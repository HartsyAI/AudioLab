using System.Globalization;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace AudioLab.Web.Interop;

/// <summary>One explicit Web MIDI permission request and at most one listening input. No output or system-exclusive access.</summary>
[SupportedOSPlatform("browser")]
internal sealed partial class BrowserMidi : IMidiPorts
{
    private readonly JSObject _access;
    private readonly List<JSObject> _ports = [];
    private readonly List<string> _names = [];
    private JSObject? _input;
    private JSObject? _messages;
    private JSObject? _changes;
    private JSObject? _blur;
    private bool _disposed;

    private BrowserMidi(JSObject access) => _access = access;

    /// <inheritdoc />
    public IReadOnlyList<string> Names => _names;

    internal static bool Supported
    {
        get
        {
            using JSObject navigator = JSHost.GlobalThis.GetPropertyAsJSObject("navigator")!;
            return navigator.HasProperty("requestMIDIAccess");
        }
    }

    internal static async Task<BrowserMidi> RequestAsync()
    {
        BrowserMidi? session = null;
        try
        {
            session = new BrowserMidi(await Request());
            using JSObject inputs = session._access.GetPropertyAsJSObject("inputs")!;
            using JSObject entries = From(inputs);
            int count = entries.GetPropertyAsInt32("length");
            for (int index = 0; index < count; index++)
            {
                using JSObject entry = entries.GetPropertyAsJSObject(index.ToString(CultureInfo.InvariantCulture))!;
                JSObject port = entry.GetPropertyAsJSObject("1")!;
                session._ports.Add(port);
                string? name = port.GetPropertyAsString("name");
                session._names.Add(string.IsNullOrWhiteSpace(name) ? $"Input {index + 1}" : name);
            }
            return session;
        }
        catch (JSException exception)
        {
            if (session is not null)
            {
                await session.DisposeAsync();
            }
            throw new InvalidOperationException("Could not list MIDI inputs. Check this site's MIDI permission.", exception);
        }
    }

    /// <inheritdoc />
    public async Task ListenAsync(int index, Action<int, int, int, double> receive, Action disconnect)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        JSObject port = _ports[index];
        _input = port;
        try
        {
            _changes = Bind(change =>
            {
                using JSObject released = change;
                if (!_disposed && port.GetPropertyAsString("state") == "disconnected")
                {
                    disconnect();
                }
            }, null);
            _blur = Bind(blur =>
            {
                using JSObject released = blur;
                if (!_disposed)
                {
                    disconnect();
                }
            }, null);
            Add(port, "statechange", _changes);
            Add(JSHost.GlobalThis, "blur", _blur);
            await Open(port);
            if (_disposed)
            {
                return;
            }
            if (port.GetPropertyAsString("state") != "connected" || port.GetPropertyAsString("connection") != "open")
            {
                throw new InvalidOperationException("The MIDI input is disconnected.");
            }
            _messages = Bind(message =>
            {
                using JSObject released = message;
                if (_disposed)
                {
                    return;
                }
                using JSObject data = message.GetPropertyAsJSObject("data")!;
                int length = data.GetPropertyAsInt32("length");
                double age = Math.Max(0, Now() - message.GetPropertyAsDouble("timeStamp")) / 1000;
                if (length == 3)
                {
                    receive(data.GetPropertyAsInt32("0"), data.GetPropertyAsInt32("1"), data.GetPropertyAsInt32("2"), age);
                }
                else if (length == 1 && data.GetPropertyAsInt32("0") == 255)
                {
                    receive(255, 0, 0, age);
                }
            }, null);
            Add(port, "midimessage", _messages);
        }
        catch (JSException exception)
        {
            throw new InvalidOperationException("Could not open the MIDI input. Check the device and reconnect.", exception);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        try
        {
            if (_input is { } port)
            {
                Detach(port, "midimessage", _messages);
                Detach(port, "statechange", _changes);
                Detach(JSHost.GlobalThis, "blur", _blur);
                await Close(port);
            }
        }
        catch (JSException)
        {
            // The input can already be gone after a disconnect.
        }
        finally
        {
            foreach (JSObject port in _ports)
            {
                port.Dispose();
            }
            _access.Dispose();
        }
    }

    private static void Detach(JSObject target, string type, JSObject? listener)
    {
        if (listener is not null)
        {
            Remove(target, type, listener);
            listener.Dispose();
        }
    }

    [JSImport("globalThis.performance.now")]
    private static partial double Now();

    [JSImport("globalThis.navigator.requestMIDIAccess")]
    [return: JSMarshalAs<JSType.Promise<JSType.Object>>]
    private static partial Task<JSObject> Request();

    [JSImport("globalThis.Array.from")]
    private static partial JSObject From(JSObject map);

    [JSImport("globalThis.MIDIPort.prototype.open.call")]
    [return: JSMarshalAs<JSType.Promise<JSType.Void>>]
    private static partial Task Open(JSObject port);

    [JSImport("globalThis.MIDIPort.prototype.close.call")]
    [return: JSMarshalAs<JSType.Promise<JSType.Void>>]
    private static partial Task Close(JSObject port);

    [JSImport("globalThis.Function.prototype.bind.call")]
    private static partial JSObject Bind([JSMarshalAs<JSType.Function<JSType.Object>>] Action<JSObject> callback, JSObject? thisArgument);

    [JSImport("globalThis.EventTarget.prototype.addEventListener.call")]
    private static partial void Add(JSObject target, string type, JSObject listener);

    [JSImport("globalThis.EventTarget.prototype.removeEventListener.call")]
    private static partial void Remove(JSObject target, string type, JSObject listener);
}
