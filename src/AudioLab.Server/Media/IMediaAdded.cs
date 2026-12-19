using AudioLab.Core.Model;

namespace AudioLab.Server.Media;

/// <summary>A notification after a committed upload or a new project reference. It cannot reject the change.</summary>
public interface IMediaAdded
{
    /// <summary>Queues any work for the new audio file without running a model on the upload request.</summary>
    public Task AddedAsync(MediaRecord record, CancellationToken cancellationToken);
}
