
namespace AudioLab.Core.Playback;

/// <summary>What the audio worklet counts on the audio thread and reports to the page, as numbers in an array, not text.</summary>
/// <param name="Position">The timeline frame of the next frame to be played, from the position each chunk carries.</param>
/// <param name="Fill">Frames waiting in the ring.</param>
/// <param name="MinFill">The fewest frames the ring held since the first fill.</param>
/// <param name="Events">Dropout events: runs of quanta that found less than a quantum of audio in the ring.</param>
/// <param name="Missed">Frames of silence played in place of audio.</param>
/// <param name="Primed">Whether the ring has filled once; nothing is counted before.</param>
/// <param name="Frames">The frames the audio thread has played since the context started (its <c>currentFrame</c>), whatever the ring held.</param>
/// <param name="Overflows">Chunks the worker sent while the ring was full, which were dropped; the ring never holds more than it was sized for.</param>
/// <param name="Pass">The recording pass of the chunk at the read head, or zero for ordinary playback.</param>
public sealed record WorkletStats(
    double Position, int Fill, int MinFill, long Events, long Missed, bool Primed, double Frames, long Overflows = 0, int Pass = 0);
