namespace AudioLab.Server.Generation;

/// <summary>Local components of the Stable Audio Open Small pipeline and its T5 encoder.</summary>
internal sealed record StableAudioFiles(string Transformer, string Decoder, string Conditioner, string Encoder);
