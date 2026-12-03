namespace AudioLab.Audio;

/// <summary>Called once per device buffer, on the device's audio thread, so it runs under the real-time rules.</summary>
/// <remarks>
/// The input holds at least <c>frames</c> times the stream's input channel count, and is empty when the stream has no input.
/// A device that delivers less is at fault, and the callback must count that shortfall rather than throw.
/// </remarks>
/// <param name="input">The buffer's input, interleaved; empty when the stream has no input.</param>
/// <param name="output">The buffer's output, interleaved; the callback fills it.</param>
/// <param name="frames">The frames in this buffer.</param>
/// <param name="firstFrame">The index of the buffer's first frame, counted from the start of the stream.</param>
public delegate void AudioProcessCallback(ReadOnlySpan<float> input, Span<float> output, int frames, long firstFrame);
