namespace AudioLab.Server.Generation;

/// <summary>Synthesizes English speech from a mono 24 kHz excerpt.</summary>
internal interface IReferenceSpeech
{
    public float[] Synthesize(ChatterboxFiles files, string text, float[] reference, CancellationToken cancellationToken);
}
