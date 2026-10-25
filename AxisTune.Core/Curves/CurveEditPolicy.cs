namespace AxisTune.Core.Curves;

/// <summary>Bounds an editable interior point without ever producing an inverted clamp interval.</summary>
public static class CurveEditPolicy
{
    public static bool TryConstrainInteriorX(float requestedX, float leftNeighborX, float rightNeighborX, out float constrainedX)
    {
        constrainedX = 0f;
        if (!float.IsFinite(requestedX) || !float.IsFinite(leftNeighborX) || !float.IsFinite(rightNeighborX))
            return false;

        float minimum = leftNeighborX + CurveDefinition.MinimumPointGap;
        float maximum = rightNeighborX - CurveDefinition.MinimumPointGap;
        if (minimum > maximum) return false;

        constrainedX = Math.Clamp(requestedX, minimum, maximum);
        return true;
    }
}
