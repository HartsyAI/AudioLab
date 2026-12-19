using AudioLab.Core.Model;

namespace AudioLab.Server.Generation;

/// <summary>Renders a stereo clip at the selected model's sample rate.</summary>
internal interface ISoundGenerator<in TFiles>
{
    public (float[] Left, float[] Right) Generate(TFiles files, GenerateSound request, CancellationToken cancellationToken);
}
