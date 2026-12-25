using AudioLab.Audio;
using AudioLab.Audio.Wav;
using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using AudioLab.Server.Media;
using AudioLab.Server.Render;
using HartsyInference.Engine.Registry;

namespace AudioLab.Server.Stems;

/// <summary>Runs one local separation at a time and stores the chosen outputs. Project edits remain commands.</summary>
internal sealed partial class StemService(
    AudioLabOptions options,
    StemCatalog catalog,
    MediaService media,
    IStemSeparator separator,
    ILogger<StemService> logger)
{
    private static readonly WavOptions _format = new() { Format = WavFormat.Float32 };
    private int _running;

    internal async Task<IResult> RunAsync(UserId user, MediaId id, StemRequest request, CancellationToken cancellationToken)
    {
        if (options.Door.Kind != DoorKind.Desktop)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Stem separation requires the desktop app.");
        }
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            return Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "Another separation is still running.");
        }
        try
        {
            StemSeparatorInfo config = StemCatalog.Configuration(request.Model) ?? throw new MediaRejectedException("Unknown stem model.");
            Validate(request, config);
            string path = catalog.Checkpoint(request.Model) ?? throw new MediaRejectedException("The stem checkpoint is missing.");
            MediaLimits limits = await media.LimitsAsync(user, cancellationToken);
            await using FileStream stream = media.OpenContent(user, id);
            WavHeader selection = WavExcerpt.Interval(stream, request.Offset, request.Length);
            int frames = CheckSize(request, selection, config, limits);
            // Keep the slot until the current native call returns, even after a disconnect.
            (float[] Left, float[] Right)[] parts = await Task.Run(
                () => Separate(stream, selection, config, path, cancellationToken), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            StemFiles saved = await SaveAsync(user, config, request, parts, frames, cancellationToken);
            return Results.Json(saved, MediaJsonContext.Default.StemFiles);
        }
        catch (WavFormatException exception)
        {
            throw new MediaRejectedException(exception.Message);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private static void Validate(StemRequest request, StemSeparatorInfo config)
    {
        if (request.Outputs is not { Count: >= 1 } || request.Outputs.Count > config.Sources.Count
            || request.Outputs.Any(name => name != "instrumental" && !config.Sources.Contains(name))
            || request.Outputs.Distinct(StringComparer.Ordinal).Count() != request.Outputs.Count
            || request.Outputs.Contains("instrumental") && request.Outputs.Any(name => name is not ("vocals" or "instrumental")))
        {
            throw new MediaRejectedException("Choose distinct outputs of this model. Only vocals can accompany an instrumental.");
        }
    }

    private int CheckSize(StemRequest request, WavHeader selection, StemSeparatorInfo config, MediaLimits limits)
    {
        int channels = Math.Min(selection.Channels, 2);
        double target = Math.Round(request.Length * config.SampleRate);
        if (request.Length > options.Render.MaxSeconds || selection.Frames > Array.MaxLength || target is < 1 or > int.MaxValue
            || selection.Frames * channels * sizeof(float) > options.Render.MaxDecodedBytesPerFile)
        {
            throw new MediaRejectedException("Choose a shorter clip with at least one complete output frame.");
        }
        int frames = (int)target;
        long stereoBytes = (long)frames * 2 * sizeof(float);
        long bytes = WavStreamWriter.SizeOf(frames, _format);
        // Budget source, converted input, both model inputs, all model outputs, backing sum and one encoded file.
        long total = selection.Frames * channels * sizeof(float) + stereoBytes * (config.Sources.Count + 3) + bytes;
        if (stereoBytes > options.Render.MaxDecodedBytesPerFile || total > options.Render.MaxDecodedBytesPerRender
            || bytes > Math.Min(Array.MaxLength, limits.MaxUploadBytes))
        {
            throw new MediaRejectedException("The selection is too large for stem separation. Trim the clip and try again.");
        }
        if (request.Outputs.Count > limits.FilesRemaining || request.Outputs.Count * bytes > limits.BytesRemaining)
        {
            throw new MediaQuotaExceededException("There is not enough room in Media for the selected outputs.");
        }
        return frames;
    }

    private (float[] Left, float[] Right)[] Separate(
        FileStream stream, WavHeader header, StemSeparatorInfo config, string path, CancellationToken cancellationToken)
    {
        PcmAudio source = UserMediaSource.Decode(stream, header, Math.Min(header.Channels, 2), cancellationToken);
        PcmAudio audio = Resampler.ToRate(source, config.SampleRate, cancellationToken);
        if (audio.Frames == 0)
        {
            throw new MediaRejectedException("Select a longer section of audio.");
        }
        try
        {
            (float[] Left, float[] Right)[] parts = separator.Separate(path, config, audio, cancellationToken);
            if (parts.Length != config.Sources.Count || parts.Any(part => part.Left.Length != audio.Frames || part.Right.Length != audio.Frames))
            {
                throw new InvalidDataException("The model returned the wrong number of stems or frames.");
            }
            return parts;
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            SeparationFailed(logger, exception);
            throw new MediaRejectedException("Could not separate the audio. Check the selected model and its checkpoint.");
        }
    }

    private async Task<StemFiles> SaveAsync(
        UserId user, StemSeparatorInfo config, StemRequest request, (float[] Left, float[] Right)[] parts, int frames, CancellationToken token)
    {
        Dictionary<string, MediaSummary> files = new(StringComparer.Ordinal);
        List<MediaRecord> saved = [];
        try
        {
            foreach (string name in request.Outputs)
            {
                token.ThrowIfCancellationRequested();
                using MemoryStream wav = Encode(config, parts, name, frames, token);
                MediaRecord file = await media.StoreFileAsync(user, name + ".wav", wav, wav.Length, token);
                saved.Add(file);
                files.Add(name, MediaSummary.Of(file));
            }
        }
        catch
        {
            foreach (MediaRecord file in saved)
            {
                try
                {
                    await media.DeleteAsync(user, file.Id, CancellationToken.None);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    MediaLog.NotRemoved(logger, file.Id.Value, exception.GetType().Name);
                }
            }
            throw;
        }
        foreach (MediaRecord file in saved)
        {
            await media.NotifyAddedAsync(file);
        }
        return new StemFiles(files);
    }

    private static MemoryStream Encode(
        StemSeparatorInfo config, (float[] Left, float[] Right)[] parts, string name, int frames, CancellationToken token)
    {
        MemoryStream output = new((int)WavStreamWriter.SizeOf(frames, _format));
        try
        {
            WavStreamWriter writer = new(output, config.SampleRate, frames, _format);
            writer.WriteHeader();
            float[] left = new float[8192];
            float[] right = new float[left.Length];
            for (int start = 0; start < frames; start += left.Length)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Min(left.Length, frames - start);
                Array.Clear(left);
                Array.Clear(right);
                for (int part = 0; part < parts.Length; part++)
                {
                    if (name == "instrumental" ? config.Sources[part] == "vocals" : config.Sources[part] != name)
                    {
                        continue;
                    }
                    // A fractional selection can lose an edge frame. Pad only from silence, never from outside the interval.
                    int available = Math.Min(count, parts[part].Left.Length - start);
                    for (int i = 0; i < available; i++)
                    {
                        left[i] += parts[part].Left[start + i];
                        right[i] += parts[part].Right[start + i];
                    }
                }
                writer.Write(left.AsSpan(0, count), right.AsSpan(0, count));
            }
            writer.Complete();
            if (writer.NonFiniteSamples != 0)
            {
                throw new MediaRejectedException("The model returned an invalid audio sample.");
            }
            output.Position = 0;
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The local stem separator failed.")]
    private static partial void SeparationFailed(ILogger logger, Exception exception);
}
