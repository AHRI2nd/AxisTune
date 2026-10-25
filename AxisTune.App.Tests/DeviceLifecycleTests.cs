using AxisTune.App.Services;
using AxisTune.Input.Sdl;

namespace AxisTune.App.Tests;

public sealed class DeviceLifecycleTests
{
    [Fact]
    public void Reconnect_SelectsOnlyOneExactPnPPathMatch()
    {
        var candidate = new DetectedGamepad(17, "Controller", GamepadKind.Xbox, 0x045E, 0x028E, true,
            @"\\?\HID#VID_045E&PID_028E#INSTANCE_A");

        var selected = DeviceSelectionPolicy.FindUniquePathMatch([candidate], candidate.DevicePath);

        Assert.Equal(candidate.InstanceId, selected?.InstanceId);
    }

    [Fact]
    public void Reconnect_DoesNotGuessFromNameOrModelWhenPathIsMissing()
    {
        var candidate = new DetectedGamepad(17, "Xbox Controller", GamepadKind.Xbox, 0x045E, 0x028E, true);

        Assert.Null(DeviceSelectionPolicy.FindUniquePathMatch([candidate], @"HID\OLD_PATH"));
    }

    [Fact]
    public void Reconnect_RejectsAmbiguousExactPathMatches()
    {
        var first = new DetectedGamepad(17, "Controller A", GamepadKind.Xbox, 0x045E, 0x028E, true, "same-path");
        var second = new DetectedGamepad(18, "Controller B", GamepadKind.Xbox, 0x045E, 0x028E, true, "same-path");

        Assert.Null(DeviceSelectionPolicy.FindUniquePathMatch([first, second], "same-path"));
    }
}
