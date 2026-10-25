using Nefarius.Utilities.DeviceManagement.PnP;

namespace AxisTune.Output.HidHide;

public enum HideTargetStatus
{
    Supported,
    Unsupported,
}

public sealed record DeviceIdentity(
    string? InstanceId,
    bool IsHidInterface,
    bool IsXInput,
    IReadOnlyList<string> VerifiedXInputInstanceIds);

public sealed record HideTargetResolution(
    HideTargetStatus Status,
    IReadOnlyList<string> InstanceIds,
    string? Reason = null);

/// <summary>
/// SDL이 보고한 HID 인터페이스 경로(symbolic link)를 HidHide가 숨길 수 있는
/// 장치 instance id로 변환한다. 정확한 HID 인터페이스만 반환하며, 복합 장치의
/// 부모 노드는 다른 기능도 숨길 수 있어 포함하지 않는다.
/// </summary>
public static class DeviceLocator
{
    private static readonly string[] ViGEmBusHardwareIds =
    [
        @"Nefarius\ViGEmBus\Gen1",
        @"Root\ViGEmBus",
    ];

    /// <summary>
    /// Identify ViGEm children by a known bus hardware ID in their PnP ancestry.
    /// VID/PID is deliberately insufficient because physical Xbox 360 pads use the same IDs.
    /// </summary>
    public static bool IsViGEmVirtualDevice(string? sdlInterfacePath)
    {
        if (string.IsNullOrWhiteSpace(sdlInterfacePath)
            || !sdlInterfacePath.StartsWith("\\\\?\\HID#", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            string? instanceId = PnPDevice.GetInstanceIdFromInterfaceId(sdlInterfacePath);
            if (string.IsNullOrWhiteSpace(instanceId)) return false;

            IPnPDevice? device = PnPDevice.GetDeviceByInstanceId(instanceId, DeviceLocationFlags.Normal);
            for (int depth = 0; device is not null && depth < 32; depth++, device = device.Parent)
                if (HasViGEmBusHardwareId(device.HardwareIds))
                    return true;
        }
        catch
        {
            // Unknown PnP identity is not enough to exclude a device from the user's list.
        }

        return false;
    }

    public static bool HasViGEmBusHardwareId(IEnumerable<string>? hardwareIds)
        => hardwareIds is not null && hardwareIds.Any(id =>
            ViGEmBusHardwareIds.Contains(id, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Resolve only an exact HID interface for DirectInput. Parent nodes can represent a
    /// Bluetooth adapter or unrelated composite function, so they are never inferred here.
    /// </summary>
    public static HideTargetResolution ResolveHideTargets(DeviceIdentity device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.IsXInput)
        {
            string[] verified = device.VerifiedXInputInstanceIds
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return verified.Length == 0
                ? new HideTargetResolution(HideTargetStatus.Unsupported, [], "No XInput device relationship was verified by the installed driver inventory.")
                : new HideTargetResolution(HideTargetStatus.Supported, verified);
        }

        if (!device.IsHidInterface || string.IsNullOrWhiteSpace(device.InstanceId))
            return new HideTargetResolution(HideTargetStatus.Unsupported, [], "The selected controller has no verified HID interface instance.");

        return new HideTargetResolution(HideTargetStatus.Supported, [device.InstanceId]);
    }

    /// <summary>Resolve the SDL path to the exact HID interface; no parent expansion is performed.</summary>
    public static HideTargetResolution ResolveHideTargets(string? sdlInterfacePath, bool isXInput = false)
    {
        if (string.IsNullOrWhiteSpace(sdlInterfacePath)
            || !sdlInterfacePath.StartsWith("\\\\?\\HID#", StringComparison.OrdinalIgnoreCase))
            return new HideTargetResolution(HideTargetStatus.Unsupported, [], "SDL did not provide a HID interface path.");

        try
        {
            string? instanceId = PnPDevice.GetInstanceIdFromInterfaceId(sdlInterfacePath);
            if (string.IsNullOrEmpty(instanceId))
                return new HideTargetResolution(HideTargetStatus.Unsupported, [], "The HID interface has no PnP instance identity.");
            return ResolveHideTargets(new DeviceIdentity(instanceId, IsHidInterface: true, isXInput, []));
        }
        catch
        {
            return new HideTargetResolution(HideTargetStatus.Unsupported, [], "The HID interface could not be resolved in the PnP inventory.");
        }
    }
}
