namespace AudioLab.Engine;

/// <summary>A fresh device sample and the host's generation state. Unknown host state never counts as idle.</summary>
/// <param name="Device">Canonical identifier of the measured device.</param>
/// <param name="FreeBytes">Available bytes on that device, negative if unknown.</param>
/// <param name="DeviceIdle">True only when the device has no active, queued or model-loading work on that device.</param>
/// <param name="Timestamp">Local monotonic capture time from the coordinator's clock.</param>
public readonly record struct VramReading(string Device, long FreeBytes, bool? DeviceIdle, long Timestamp);
