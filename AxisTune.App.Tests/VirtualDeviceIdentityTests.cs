using AxisTune.Output.HidHide;

namespace AxisTune.App.Tests;

public sealed class VirtualDeviceIdentityTests
{
    [Fact]
    public void PhysicalXbox360HardwareIds_AreNotClassifiedAsViGEm()
    {
        string[] physicalXbox = [@"USB\VID_045E&PID_028E&IG_00", @"USB\VID_045E&PID_028E"];

        Assert.False(DeviceLocator.HasViGEmBusHardwareId(physicalXbox));
    }

    [Fact]
    public void KnownViGEmBusHardwareIdInAncestry_IsClassifiedAsVirtual()
    {
        string[] virtualXbox = [@"HID\VID_045E&PID_028E&IG_00", @"Nefarius\ViGEmBus\Gen1"];

        Assert.True(DeviceLocator.HasViGEmBusHardwareId(virtualXbox));
    }

    [Fact]
    public void LegacyViGEmBusHardwareId_IsRecognizedCaseInsensitively()
    {
        Assert.True(DeviceLocator.HasViGEmBusHardwareId([@"root\vigembus"]));
    }

    [Fact]
    public void UnknownOrMissingIdentity_IsNotExcluded()
    {
        Assert.False(DeviceLocator.HasViGEmBusHardwareId(null));
        Assert.False(DeviceLocator.HasViGEmBusHardwareId([@"USB\VID_045E&PID_028E"]));
    }
}
