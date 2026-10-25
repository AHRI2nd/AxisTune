using AxisTune.Output.HidHide;

namespace AxisTune.App.Tests;

public sealed class HideTargetTests
{
    [Fact]
    public void DirectInputTargetsOnlyVerifiedHidInterface()
    {
        var identity = new DeviceIdentity("HID\\VID_1234&PID_5678\\COL01", true, false, ["USB\\SHARED_PARENT"]);

        var result = DeviceLocator.ResolveHideTargets(identity);

        Assert.Equal(HideTargetStatus.Supported, result.Status);
        Assert.Equal(["HID\\VID_1234&PID_5678\\COL01"], result.InstanceIds);
    }

    [Fact]
    public void XInputWithoutVerifiedRelatedNodesIsUnsupported()
    {
        var identity = new DeviceIdentity("HID\\VID_045E&PID_02FF\\COL01", true, true, []);

        var result = DeviceLocator.ResolveHideTargets(identity);

        Assert.Equal(HideTargetStatus.Unsupported, result.Status);
        Assert.Empty(result.InstanceIds);
    }

    [Fact]
    public void XInputUsesOnlyInventoryVerifiedNodes()
    {
        var identity = new DeviceIdentity("HID\\CONTROLLER\\COL01", true, true,
            ["USB\\CONFIRMED_BASE", "HID\\CONFIRMED_XUSB"]);

        var result = DeviceLocator.ResolveHideTargets(identity);

        Assert.Equal(HideTargetStatus.Supported, result.Status);
        Assert.Equal(["USB\\CONFIRMED_BASE", "HID\\CONFIRMED_XUSB"], result.InstanceIds);
    }

    [Fact]
    public void NonHidInterfaceIsUnsupported()
    {
        var result = DeviceLocator.ResolveHideTargets(new DeviceIdentity("USB\\DEVICE", false, false, []));

        Assert.Equal(HideTargetStatus.Unsupported, result.Status);
        Assert.Empty(result.InstanceIds);
    }
}
