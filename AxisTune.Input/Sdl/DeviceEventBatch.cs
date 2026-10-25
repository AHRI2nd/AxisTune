namespace AxisTune.Input.Sdl;

/// <summary>Coalesced SDL device events collected on the input thread.</summary>
public readonly record struct DeviceEventBatch(bool HasDeviceChanges, bool SelectedDeviceRemoved);
