using AxisTune.Core.Axis;
using AxisTune.Core.Curves;

namespace AxisTune.Core.Tests;

public sealed class AxisInvariantTests
{
    [Theory]
    [InlineData(float.NaN, 1f, 0f, 0f)]
    [InlineData(0f, float.PositiveInfinity, 0f, 0f)]
    [InlineData(0.5f, 0.5005f, 0f, 0f)]
    [InlineData(0f, 1f, 0.7f, 0.3f)]
    [InlineData(0f, 1f, -0.1f, 0f)]
    public void InvalidRangesAndDeadzones_AreRejected(float min, float max, float inner, float outer)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new AxisConfig(AxisKind.Bipolar, min, max, inner, outer));

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void NonFiniteRawInput_ReturnsNeutralEvenWhenInverted(float raw)
    {
        var cfg = new AxisConfig(AxisKind.Unipolar, invert: true);
        Assert.Equal(0f, cfg.Process(raw));
    }

    [Fact]
    public void MinimumSupportedSpan_IsAccepted()
    {
        var cfg = new AxisConfig(AxisKind.Unipolar, inputMin: 0.25f, inputMax: 0.251f);
        Assert.Equal(1f, cfg.Process(0.251f));
    }
}
