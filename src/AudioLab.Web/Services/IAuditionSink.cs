using AudioLab.Core.Model;

namespace AudioLab.Web.Services;

/// <summary>Where the notes the user touches in the piano roll are heard: the seam to the engine host, which cannot play a live note yet.</summary>
/// <remarks>
/// The piano roll has no audio path of its own (D5). <see cref="PlaybackService"/> sends notes to the worker's live host (D60).
/// A key can be released while the engine is starting or its sample is loading.
/// </remarks>
public interface IAuditionSink
{
    /// <summary>Why a note cannot be heard now, in one sentence, or null when it can.</summary>
    public string? Unavailable { get; }

    /// <summary>Starts a note on the instrument of a track and keeps it sounding until <see cref="NoteOffAsync"/>.</summary>
    /// <param name="track">The instrument track whose sound is used.</param>
    /// <param name="pitch">The MIDI pitch, 0 to 127.</param>
    /// <param name="velocity">The velocity, 1 to 127.</param>
    public Task NoteOnAsync(TrackId track, int pitch, int velocity);

    /// <summary>Lets a note go; a note that is not sounding is ignored.</summary>
    /// <param name="track">The instrument track the note was started on.</param>
    /// <param name="pitch">The MIDI pitch, 0 to 127.</param>
    public Task NoteOffAsync(TrackId track, int pitch);
}
