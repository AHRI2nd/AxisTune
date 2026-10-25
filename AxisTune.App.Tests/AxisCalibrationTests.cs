using AxisTune.Core.Axis;
using AxisTune.Core.Controls;
using AxisTune.Core.Curves;
using AxisTune.Core.Profiles;
using AxisTune.App.ViewModels;

namespace AxisTune.App.Tests;

public sealed class AxisCalibrationTests
{
    [Fact]
    public void AxisConfig_RejectsCollapsedRangeAndReturnsNeutralForNonFiniteInput()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AxisConfig(AxisKind.Bipolar, 0.8f, 0.8005f));
        var config = new AxisConfig(AxisKind.Unipolar, invert: true);
        Assert.Equal(0f, config.Process(float.NaN));
        Assert.Equal(0f, config.Process(float.PositiveInfinity));
    }

    [Fact]
    public void RawCalibration_ZeroRestAndSignedExtremesAreStable()
    {
        Assert.Equal(-1f, new RawAxisCalibration(RawAxisCalibrationMode.FullSignedRange).Normalize(short.MinValue));
        Assert.Equal(1f, new RawAxisCalibration(RawAxisCalibrationMode.FullSignedRange).Normalize(short.MaxValue));
        Assert.Equal(0f, new RawAxisCalibration(RawAxisCalibrationMode.PositiveHalf).Normalize(0));
        Assert.Equal(1f, new RawAxisCalibration(RawAxisCalibrationMode.NegativeHalf).Normalize(short.MinValue) * -1f);
        Assert.Equal(0f, new RawAxisCalibration(RawAxisCalibrationMode.RestAtMaximum).Normalize(short.MaxValue));
    }

    [Fact]
    public void CalibratedTriggerAndLegacyProfilesKeepTheirIntendedRestValue()
    {
        var raw = new RawJoystickState(1, 0, 0);
        raw.Axes[0] = 0;
        var legacy = new ControllerMapping([], [], [new AxisBinding(0, AxisChannel.LeftTrigger, false)]);
        var calibrated = new ControllerMapping([], [], [new AxisBinding(0, AxisChannel.LeftTrigger, false, RawAxisCalibrationMode.PositiveHalf)]);
        var state = XboxOutputState.Empty;

        legacy.Apply(raw, ref state);
        Assert.Equal(0.5f, state.LeftTrigger, 3);
        state = XboxOutputState.Empty;
        calibrated.Apply(raw, ref state);
        Assert.Equal(0f, state.LeftTrigger, 3);

        raw.Axes[0] = short.MaxValue;
        state = XboxOutputState.Empty;
        calibrated.Apply(raw, ref state);
        Assert.Equal(1f, state.LeftTrigger, 3);
    }

    [Fact]
    public void CalibrationMode_PersistsThroughMappingDto()
    {
        var mapping = new ControllerMapping([], [],
            [new AxisBinding(2, AxisChannel.RightTrigger, true, RawAxisCalibrationMode.NegativeHalf)]);

        var restored = ProfileSerializer.ToControllerMapping(ProfileSerializer.FromControllerMapping(mapping));

        Assert.Equal(RawAxisCalibrationMode.NegativeHalf, restored.Axes[0].Calibration);
        Assert.True(restored.Axes[0].Invert);
    }

    [Fact]
    public void CloseCurvePointsAreRejectedAndEditorConstraintNeverInvertsBounds()
    {
        Assert.Throws<ArgumentException>(() => new CurveDefinition(
            [new CurvePoint(0f, 0f), new CurvePoint(0.0005f, 0.5f), new CurvePoint(1f, 1f)]));
        Assert.False(CurveEditPolicy.TryConstrainInteriorX(0.5f, 0.5f, 0.501f, out _));
        Assert.True(CurveEditPolicy.TryConstrainInteriorX(0.9f, 0.2f, 0.8f, out float x));
        Assert.InRange(x, 0.201f, 0.799f);
    }

    [Fact]
    public void TuningViewModel_ClampsInterdependentRangesAndDeadzones()
    {
        var dto = ProfileSerializer.CreateDefault().Axes[0];
        var viewModel = new AxisTuningViewModel(AxisChannel.LeftStickX, "", dto);

        viewModel.InputMin = 0.95;
        Assert.True(viewModel.InputMax - viewModel.InputMin >= AxisConfig.MinimumSpan);
        viewModel.OuterDeadzone = 0.9;
        viewModel.InnerDeadzone = 0.5;
        Assert.True(viewModel.InnerDeadzone + viewModel.OuterDeadzone <= 0.999);
    }
}
