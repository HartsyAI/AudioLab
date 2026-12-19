using System.Collections.Concurrent;
using AudioLab.Audio.Wav;
using AudioLab.Core.Model;

namespace AudioLab.Server.Media;

/// <summary>Rebuilds the peak file of a media file from its bytes, one rebuild at a time for each file however many ask.</summary>
/// <remarks>Peaks are derived data. The bytes are checked as strictly as at upload, so a file whose bytes fail is reported, not hidden.</remarks>
public sealed class PeakRebuilder
{
    private readonly ILogger<PeakRebuilder> _logger;
    private readonly Func<Task>? _beforeBuild;
    private readonly ConcurrentDictionary<string, Lazy<Task>> _running = new(StringComparer.Ordinal);
    private int _rebuilds;

    /// <summary>Creates the rebuilder; <paramref name="beforeBuild"/> runs before each rebuild starts, which a test uses to hold one open.</summary>
    public PeakRebuilder(ILogger<PeakRebuilder> logger, Func<Task>? beforeBuild = null)
    {
        _logger = logger;
        _beforeBuild = beforeBuild;
    }

    /// <summary>How many rebuilds have run to the end since the server started.</summary>
    public int Rebuilds => Volatile.Read(ref _rebuilds);

    /// <summary>The rebuild of the peaks at <paramref name="peaksPath"/> from the bytes at <paramref name="dataPath"/>: the one already running, or a new one.</summary>
    /// <returns>A task that ends when the peak file is in place; it fails with <see cref="MediaRejectedException"/> when the bytes are not an accepted WAV.</returns>
    public Task EnsureAsync(string dataPath, string peaksPath)
    {
        return _running.GetOrAdd(peaksPath, _ => new Lazy<Task>(() => Task.Run(() => RunAsync(dataPath, peaksPath)))).Value;
    }

    // Whole means a peak file whose header, table and length are what this very file needs; damage inside the values is not seen.
    internal static bool PeaksAreWhole(string path, int channels, int sampleRate, long frames)
    {
        try
        {
            using FileStream stream = MediaStore.OpenForReading(path);
            byte[] head = new byte[Math.Min(stream.Length, PeakFile.HeaderBytes + (PeakFile.LevelEntryBytes * PeakFile.MaxLevels))];
            stream.ReadExactly(head);
            PeakHeader header = PeakFile.ReadHeader(head);
            return header.Channels == channels && header.SampleRate == sampleRate
                && header.Frames == frames && header.TotalBytes == stream.Length;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private async Task RunAsync(string dataPath, string peaksPath)
    {
        try
        {
            await RebuildIfNeededAsync(dataPath, peaksPath);
        }
        finally
        {
            // Only the winning lazy removes its entry, before waiters can observe completion and request another repair.
            _running.TryRemove(peaksPath, out _);
        }
    }

    private async Task RebuildIfNeededAsync(string dataPath, string peaksPath)
    {
        if (_beforeBuild is not null)
        {
            await _beforeBuild();
        }
        PeakData peaks;
        await using (FileStream data = MediaStore.OpenForReading(dataPath))
        {
            try
            {
                WavHeader format = WavReader.Read(data);
                // A request or the startup scan can observe a miss and join after a preceding build has already left the queue.
                if (PeaksAreWhole(peaksPath, format.Channels, format.SampleRate, format.Frames))
                {
                    return;
                }
                await WavReader.RequireFiniteAsync(data, format, CancellationToken.None);
                peaks = await PeakComputer.ComputeAsync(data, format, CancellationToken.None);
            }
            catch (WavFormatException exception)
            {
                throw new MediaRejectedException(exception.Message);
            }
        }
        string temp = $"{peaksPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            FileStreamOptions options = new()
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous,
            };
            await using (FileStream file = new(temp, options))
            {
                await file.WriteAsync(PeakFile.Write(peaks));
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, peaksPath, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
        Interlocked.Increment(ref _rebuilds);
        MediaLog.PeaksRebuilt(_logger, Path.GetFileName(peaksPath));
    }
}
