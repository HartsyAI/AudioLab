using AudioLab.Core.Model;

namespace AudioLab.Server.Generation;

/// <summary>Produces mono PCM at the Kokoro sample rate from files resolved by the server.</summary>
internal interface ISpeechSynthesizer
{
    public float[] Synthesize(KokoroFiles files, GenerateSpeech request, int maxFrames, CancellationToken cancellationToken);
}
