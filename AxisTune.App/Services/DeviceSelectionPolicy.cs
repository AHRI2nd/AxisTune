using AxisTune.Input.Sdl;

namespace AxisTune.App.Services;

public static class DeviceSelectionPolicy
{
    /// <summary>Reconnect only when one device has the exact prior PnP interface path.</summary>
    public static DetectedGamepad? FindUniquePathMatch(IReadOnlyList<DetectedGamepad> devices, string? devicePath)
    {
        ArgumentNullException.ThrowIfNull(devices);
        if (string.IsNullOrWhiteSpace(devicePath)) return null;

        DetectedGamepad? match = null;
        foreach (var device in devices)
        {
            if (!string.Equals(device.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase))
                continue;
            if (match is not null) return null;
            match = device;
        }
        return match;
    }
}
