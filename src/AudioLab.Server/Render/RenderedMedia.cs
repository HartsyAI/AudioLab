using System.IO.Pipelines;
using AudioLab.Core.Model;
using AudioLab.Server.Media;

namespace AudioLab.Server.Render;

/// <summary>Streams an export through the media store with bounded buffering. Both sides must stop before the render lease is released.</summary>
internal static class RenderedMedia
{
    internal static async Task<MediaRecord> StoreAsync(UserId user, PreparedExport export, MediaService media, CancellationTokenSource stop)
    {
        Pipe pipe = new();
        Task writer = WriteAsync(export, pipe.Writer);
        try
        {
            await using Stream input = pipe.Reader.AsStream(leaveOpen: true);
            return await media.UploadAsync(user, export.FileName, input, export.Length, stop.Token);
        }
        finally
        {
            if (!writer.IsCompleted)
            {
                await stop.CancelAsync();
            }
            await pipe.Reader.CompleteAsync();
            await writer;
        }
    }

    private static async Task WriteAsync(PreparedExport export, PipeWriter writer)
    {
        Exception? failure = null;
        try
        {
            await using Stream output = writer.AsStream(leaveOpen: true);
            await export.WriteAsync(output);
        }
        catch (Exception exception)
        {
            // Propagate the render error through the read so the upload cannot commit a truncated WAV.
            failure = exception;
        }
        finally
        {
            await writer.CompleteAsync(failure);
        }
    }
}
