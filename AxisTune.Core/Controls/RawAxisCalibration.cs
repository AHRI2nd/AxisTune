namespace AxisTune.Core.Controls;

public enum RawAxisCalibrationMode
{
    /// <summary>Compatibility with profiles created before explicit calibration existed.</summary>
    LegacySigned = 0,
    FullSignedRange = 1,
    PositiveHalf = 2,
    NegativeHalf = 3,
    RestAtMaximum = 4,
}

/// <summary>Converts SDL signed 16-bit axes into a documented, finite normalized domain.</summary>
public readonly struct RawAxisCalibration
{
    public RawAxisCalibrationMode Mode { get; }

    public RawAxisCalibration(RawAxisCalibrationMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        Mode = mode;
    }

    public float Normalize(short raw) => Normalize(raw, Mode);

    public float Normalize(float raw) => Normalize(raw, Mode);

    /// <summary>Allocation-free hot-path conversion; mode validity is checked when bindings are created/loaded.</summary>
    public static float Normalize(short raw, RawAxisCalibrationMode mode) => Normalize((float)raw, mode);

    public static float Normalize(float raw, RawAxisCalibrationMode mode)
    {
        if (!float.IsFinite(raw)) return 0f;
        raw = Math.Clamp(raw, short.MinValue, short.MaxValue);
        return mode switch
        {
            RawAxisCalibrationMode.LegacySigned or RawAxisCalibrationMode.FullSignedRange
                => Math.Clamp(raw / short.MaxValue, -1f, 1f),
            RawAxisCalibrationMode.PositiveHalf
                => Math.Clamp(raw, 0f, short.MaxValue) / short.MaxValue,
            RawAxisCalibrationMode.NegativeHalf
                => Math.Clamp(raw, short.MinValue, 0f) / 32768f,
            RawAxisCalibrationMode.RestAtMaximum
                => (short.MaxValue - raw) / 65535f,
            _ => 0f,
        };
    }
}
