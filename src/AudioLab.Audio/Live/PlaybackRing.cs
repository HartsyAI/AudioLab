using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace AudioLab.Audio.Live;

/// <summary>The ring, the credits and the dropout counter of the AudioWorklet half of <c>audio-shim.js</c>, held in C# so a test can drive them.</summary>
/// <remarks>
/// The shim cannot run in a test, so its rules live here. Change one and the other must change in the same pull request (D60).
/// A dropout is a quantum that found less than a quantum in the ring while audio was due: the chunk at the read head is audible, or the ring is
/// dry, the page has asked to play and the newest chunk the worker sent has a plan.
/// </remarks>
internal sealed class PlaybackRing(int chunk, int slots)
{
    private readonly int _capacity = chunk * slots;
    private readonly float[] _left = new float[chunk * slots];
    private readonly double[] _starts = new double[slots];
    private readonly int[] _passes = new int[slots];
    private readonly byte[] _state = new byte[slots];
    private int _written;
    private int _read;
    private int _consumed;
    private bool _inRun;
    private bool _playing;
    private bool _newestPlan;

    /// <summary>Frames waiting in the ring.</summary>
    public int Fill { get; private set; }

    /// <summary>Whether the ring has filled once.</summary>
    public bool Primed { get; private set; }

    /// <summary>Dropouts: runs of quanta that found too little audio while audio was due.</summary>
    public long Events { get; private set; }

    /// <summary>Frames of silence played in place of due audio.</summary>
    public long Missed { get; private set; }

    /// <summary>Chunks the worker sent while the ring was full, which were dropped.</summary>
    public long Overflows { get; private set; }

    /// <summary>The credits the worker has not answered yet.</summary>
    public int Credits { get; private set; }

    /// <summary>The timeline frame of the next frame to play.</summary>
    public double Position => _starts[_read / chunk] + (_read % chunk);

    /// <summary>The playback pass of the chunk at the read head.</summary>
    public int Pass => _passes[_read / chunk];

    /// <summary>The credits sent when the port connects: one for each slot.</summary>
    public void Connect() => Credits += slots;

    /// <summary>The page asked to play (true) or to pause or stop (false); sent on the node's port, not in a chunk.</summary>
    public void Transport(bool playing) => _playing = playing;

    /// <summary>Takes one chunk as the worker sends it; a chunk that does not fit is dropped and counted.</summary>
    public void Push(byte[] bytes)
    {
        Credits--;
        if (Fill + chunk > _capacity)
        {
            Overflows++;
            return;
        }
        int at = _written % slots * chunk;
        ReadOnlySpan<float> samples = MemoryMarshal.Cast<byte, float>(bytes.AsSpan(LiveHost.HeaderBytes));
        samples[..chunk].CopyTo(_left.AsSpan(at, chunk));
        _starts[_written % slots] = BinaryPrimitives.ReadDoubleLittleEndian(bytes);
        _state[_written % slots] = (byte)BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(8));
        _passes[_written % slots] = (int)BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(16));
        _newestPlan = _state[_written % slots] != LiveHost.NoPlan;
        _written++;
        Fill += chunk;
        if (!Primed && Fill >= _capacity)
        {
            Primed = true;
        }
    }

    /// <summary>Plays one quantum and returns how many chunks it asks the worker for.</summary>
    public int Process(int quantum)
    {
        int credits = 0;
        if (!Primed)
        {
            return credits;
        }
        int got = Math.Min(Fill, quantum);
        // A partial read goes by the chunk at the head, so a quantum that ends a chunk that is not due hides up to one quantum of due
        // silence after it (D60); with the chunk a whole number of quanta, as it is, no read is partial.
        bool due = got > 0 ? _state[_read / chunk] == LiveHost.Audible : _playing && _newestPlan;
        _read = (_read + got) % _capacity;
        Fill -= got;
        _consumed += got;
        if (got < quantum && due)
        {
            Missed += quantum - got;
            if (!_inRun)
            {
                Events++;
                _inRun = true;
            }
        }
        else
        {
            _inRun = false;
        }
        while (_consumed >= chunk)
        {
            _consumed -= chunk;
            credits++;
        }
        Credits += credits;
        return credits;
    }
}
