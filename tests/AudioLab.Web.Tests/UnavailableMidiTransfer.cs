using AudioLab.Core.Api;
using AudioLab.Core.Model;
using AudioLab.Web.Services;

namespace AudioLab.Web.Tests;

/// <summary>A test client that refuses transfers and catches calls made while the controls are disabled.</summary>
internal sealed class UnavailableMidiTransfer : IMidiTransfer
{
    private const string Reason = "MIDI file transfer is unavailable.";

    /// <inheritdoc />
    public string? Unavailable => Reason;

    /// <inheritdoc />
    public Task<MidiTakeResult> SaveAsync(ProjectId project, TrackId track, MidiTake take, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(Reason);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Always: nothing is sent, and a success is never made up.</exception>
    public Task<MidiImportResult> ImportAsync(
        ProjectId project,
        TrackId track,
        string name,
        double start,
        Stream file,
        CancellationToken cancellationToken = default)
    {
        throw new InvalidOperationException(Reason);
    }

    /// <inheritdoc />
    public Uri? ExportAddress(ProjectId project, ClipId clip) => null;
}
