using AudioLab.Core.Model;

namespace AudioLab.Server.Generation;

/// <summary>Renders a stereo clip at the selected model's sample rate.</summary>
internal interface ISoundGenerator
{
    public (float[] Left, float[] Right) Generate(StableAudioFiles files, GenerateSound request, CancellationToken cancellationToken);
}
