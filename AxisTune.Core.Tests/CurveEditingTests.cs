using AxisTune.Core.Curves;

namespace AxisTune.Core.Tests;

public sealed class CurveEditingTests
{
    [Theory]
    [MemberData(nameof(InvalidCurves))]
    public void InvalidCurveGeometry_IsRejected(CurvePoint[] points)
        => Assert.ThrowsAny<ArgumentException>(() => new CurveDefinition(points));

    public static IEnumerable<object[]> InvalidCurves()
    {
        yield return [new[] { new CurvePoint(0.1f, 0f), new CurvePoint(1f, 1f) }];
        yield return [new[] { new CurvePoint(0f, 0f), new CurvePoint(0.0005f, 0.5f), new CurvePoint(1f, 1f) }];
        yield return [new[] { new CurvePoint(0f, 0f), new CurvePoint(float.NaN, 0.5f), new CurvePoint(1f, 1f) }];
        yield return [new[] { new CurvePoint(0f, 0f), new CurvePoint(1f, float.PositiveInfinity) }];
    }

    [Fact]
    public void Lut_NonFiniteInputReturnsNeutral()
    {
        var lut = CurveLut.Identity;
        Assert.Equal(0f, lut.Evaluate(float.NaN));
        Assert.Equal(0f, lut.Evaluate(float.NegativeInfinity));
    }

    [Fact]
    public void DenseNeighbors_CannotProduceAnInvertedClampRange()
    {
        Assert.False(CurveEditPolicy.TryConstrainInteriorX(0.5f, 0.5f, 0.501f, out _));
        Assert.True(CurveEditPolicy.TryConstrainInteriorX(0.9f, 0.2f, 0.8f, out float x));
        Assert.InRange(x, 0.201f, 0.799f);
    }
}
