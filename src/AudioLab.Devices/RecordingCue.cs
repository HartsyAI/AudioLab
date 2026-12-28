using AudioLab.Audio;
using AudioLab.Core.Model;

namespace AudioLab.Devices;

/// <summary>Project playback for a duplex take. All frame positions use the device sample rate.</summary>
/// <param name="Document">The project to play, including its tempo, meter and click setting.</param>
/// <param name="Media">Supplies the project's decoded media before the stream opens.</param>
/// <param name="PunchFrame">Project frame where recording starts.</param>
/// <param name="PreRollFrames">Project frames to play immediately before recording.</param>
/// <param name="CountInBars">Zero, one or two bars before playback starts.</param>
public sealed record RecordingCue(ProjectDocument Document, IMediaSource Media, long PunchFrame, int PreRollFrames = 0, int CountInBars = 0);
