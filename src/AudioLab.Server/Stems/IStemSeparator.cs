using AudioLab.Audio;
using HartsyInference.Audio.Models.Demucs;

namespace AudioLab.Server.Stems;

/// <summary>One CPU separation with a server-selected local checkpoint. Outputs follow the model's source order.</summary>
internal interface IStemSeparator
{
    public (float[] Left, float[] Right)[] Separate(string path, HtDemucsConfig config, PcmAudio audio, CancellationToken cancellationToken);
}
