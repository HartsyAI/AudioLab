using AudioLab.Audio;
using HartsyInference.Engine.Registry;

namespace AudioLab.Server.Stems;

/// <summary>One CPU separation with a server-selected local checkpoint. Outputs follow the model's source order.</summary>
internal interface IStemSeparator
{
    public (float[] Left, float[] Right)[] Separate(string path, StemSeparatorInfo config, PcmAudio audio, CancellationToken cancellationToken);
}
