namespace AudioLab.Devices;

/// <summary>One short MIDI message: a status byte and up to two data bytes, timed on the device's clock.</summary>
/// <param name="TimestampMicroseconds">When the device received the message, in microseconds on its clock.</param>
/// <param name="Status">The status byte, 0x80 to 0xFF.</param>
/// <param name="Data1">The first data byte, or 0 when <paramref name="Length"/> is below 2.</param>
/// <param name="Data2">The second data byte, or 0 when <paramref name="Length"/> is below 3.</param>
/// <param name="Length">The bytes in the message, 1 to 3.</param>
public readonly record struct MidiShortMessage(long TimestampMicroseconds, byte Status, byte Data1, byte Data2, int Length);
