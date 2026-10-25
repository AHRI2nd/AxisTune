using AxisTune.Core.Controls;
using AxisTune.Core.Profiles;

namespace AxisTune.Core.Tests;

public sealed class RawCalibrationTests
{
    [Fact]
    public void FullSignedRange_HandlesBothShortExtremes()
    {
        var calibration = new RawAxisCalibration(RawAxisCalibrationMode.FullSignedRange);
        Assert.Equal(-1f, calibration.Normalize(short.MinValue));
        Assert.Equal(0f, calibration.Normalize(0));
        Assert.Equal(1f, calibration.Normalize(short.MaxValue));
    }

    [Fact]
    public void HalfRangeCalibration_UsesZeroAsRestAndPreservesAxisDirection()
    {
        var positive = new RawAxisCalibration(RawAxisCalibrationMode.PositiveHalf);
        var negative = new RawAxisCalibration(RawAxisCalibrationMode.NegativeHalf);
        Assert.Equal(0f, positive.Normalize(0));
        Assert.Equal(1f, positive.Normalize(short.MaxValue));
        Assert.Equal(0f, negative.Normalize(0));
        Assert.Equal(-1f, negative.Normalize(short.MinValue));
    }

    [Fact]
    public void RestAtMaximum_MapsMaximumToZeroAndMinimumToOne()
    {
        var calibration = new RawAxisCalibration(RawAxisCalibrationMode.RestAtMaximum);
        Assert.Equal(0f, calibration.Normalize(short.MaxValue));
        Assert.Equal(1f, calibration.Normalize(short.MinValue));
    }

    [Fact]
    public void LegacyMapping_RetainsSignedTriggerBehaviorWhilePositiveHalfIsZeroAtRest()
    {
        var raw = new RawJoystickState(1, 0, 0);
        var legacy = new ControllerMapping([], [], [new AxisBinding(0, AxisTune.Core.Controls.AxisChannel.LeftTrigger, false)]);
        raw.Axes[0] = 0;
        var state = XboxOutputState.Empty;
        legacy.Apply(raw, ref state);
        Assert.Equal(0.5f, state.LeftTrigger, 3); // old profiles keep their historical interpretation

        var calibrated = new ControllerMapping([], [], [new AxisBinding(0, AxisTune.Core.Controls.AxisChannel.LeftTrigger, false, RawAxisCalibrationMode.PositiveHalf)]);
        state = XboxOutputState.Empty;
        calibrated.Apply(raw, ref state);
        Assert.Equal(0f, state.LeftTrigger, 3);
        raw.Axes[0] = short.MaxValue;
        state = XboxOutputState.Empty;
        calibrated.Apply(raw, ref state);
        Assert.Equal(1f, state.LeftTrigger, 3);
    }
}
