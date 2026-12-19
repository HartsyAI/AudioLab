using AudioLab.Core.Transcription;
using AudioLab.Engine;

namespace AudioLab.Server.Transcription;

/// <summary>Resolves a speech engine selector to an actual GPU and a measured model requirement before opening the engine.</summary>
internal sealed class SpeechGpuAdmission(IVramCoordinator? coordinator, Func<SpeechModelEntry, string, VramRequest?>? resolve)
{
    internal static SpeechGpuAdmission Unverified { get; } = new(null, null);

    internal Task<VramLease> AcquireAsync(SpeechModelEntry model, string selector, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (coordinator is null || resolve?.Invoke(model, selector) is not { } request || request.Model != model.Id)
        {
            throw new VramRefusal("AudioLab cannot verify GPU capacity for this speech model. Choose CPU transcription or try again later.");
        }
        return coordinator.AcquireAsync(request, cancellationToken);
    }
}
