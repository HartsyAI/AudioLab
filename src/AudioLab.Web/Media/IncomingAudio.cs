using AudioLab.Web.Interop;

namespace AudioLab.Web.Media;

/// <summary>A file held in the browser until its recipient chooses a project and confirms the upload.</summary>
public sealed class IncomingAudio(IAudioHandoff handoff, IUploadSource file, string origin)
{
    private bool _claimed;

    /// <summary>The sender and file shown before importing.</summary>
    public string Description => $"“{file.Name}” from {origin}";

    /// <summary>Stop offering a file once the recipient decides.</summary>
    public bool Pending => !_claimed;

    /// <summary>Discard the offer without uploading.</summary>
    public void Cancel()
    {
        if (!_claimed)
        {
            _claimed = true;
            handoff.Finish("cancelled");
        }
    }

    /// <summary>Run the upload and placement once, even if the confirm button is pressed twice.</summary>
    public async Task ImportAsync(Func<IUploadSource, Task> import)
    {
        ArgumentNullException.ThrowIfNull(import);
        if (_claimed || !handoff.Take())
        {
            return;
        }
        _claimed = true;
        string status = "failed";
        try
        {
            await import(file);
            status = "imported";
        }
        finally
        {
            handoff.Finish(status);
        }
    }
}
