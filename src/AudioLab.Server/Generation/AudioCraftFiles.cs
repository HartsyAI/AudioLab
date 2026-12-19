namespace AudioLab.Server.Generation;

/// <summary>Only these local files supply the decoder, EnCodec and T5 weights.</summary>
internal sealed record AudioCraftFiles(string Decoder, string Codec, string Encoder);
