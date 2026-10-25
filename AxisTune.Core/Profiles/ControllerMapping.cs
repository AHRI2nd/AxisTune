using AxisTune.Core.Controls;

namespace AxisTune.Core.Profiles;

/// <summary>햇(POV) 방향. 값은 SDL 햇 비트마스크와 동일.</summary>
[Flags]
public enum HatDirection : byte
{
    Up = 0x01,
    Right = 0x02,
    Down = 0x04,
    Left = 0x08,
}

public readonly struct ButtonBinding
{
    public readonly int PhysicalButton;
    public readonly XboxButton Target;
    public ButtonBinding(int physicalButton, XboxButton target)
    {
        PhysicalButton = physicalButton;
        Target = target;
    }
}

public readonly struct HatBinding
{
    public readonly int Hat;
    public readonly HatDirection Direction;
    public readonly XboxButton Target;
    public HatBinding(int hat, HatDirection direction, XboxButton target)
    {
        Hat = hat;
        Direction = direction;
        Target = target;
    }
}

public readonly struct AxisBinding
{
    public readonly int PhysicalAxis;
    public readonly AxisChannel Target;
    public readonly bool Invert;
    public readonly RawAxisCalibrationMode Calibration;
    public AxisBinding(int physicalAxis, AxisChannel target, bool invert,
        RawAxisCalibrationMode calibration = RawAxisCalibrationMode.LegacySigned)
    {
        if (!Enum.IsDefined(target)) throw new ArgumentOutOfRangeException(nameof(target));
        if (!Enum.IsDefined(calibration)) throw new ArgumentOutOfRangeException(nameof(calibration));
        PhysicalAxis = physicalAxis;
        Target = target;
        Invert = invert;
        Calibration = calibration;
    }
}

/// <summary>
/// 미인식 컨트롤러의 원시 입력(<see cref="RawJoystickState"/>)을 논리 Xbox 상태로 변환하는
/// 사용자 정의 매핑(불변). <see cref="Apply"/>는 hot path에서 호출되며 할당이 없다.
/// </summary>
public sealed class ControllerMapping
{
    private readonly ButtonBinding[] _buttons;
    private readonly HatBinding[] _hats;
    private readonly AxisBinding[] _axes;

    public ControllerMapping(ButtonBinding[] buttons, HatBinding[] hats, AxisBinding[] axes)
    {
        _buttons = buttons ?? Array.Empty<ButtonBinding>();
        _hats = hats ?? Array.Empty<HatBinding>();
        _axes = axes ?? Array.Empty<AxisBinding>();
    }

    public IReadOnlyList<ButtonBinding> Buttons => _buttons;
    public IReadOnlyList<HatBinding> Hats => _hats;
    public IReadOnlyList<AxisBinding> Axes => _axes;

    public static ControllerMapping Empty { get; } =
        new(Array.Empty<ButtonBinding>(), Array.Empty<HatBinding>(), Array.Empty<AxisBinding>());

    /// <summary>원시 상태에 매핑을 적용해 논리 Xbox 상태(가공 전)를 만든다.</summary>
    public void Apply(RawJoystickState raw, ref XboxOutputState state)
    {
        XboxButton buttons = XboxButton.None;

        var bb = _buttons;
        for (int i = 0; i < bb.Length; i++)
        {
            int idx = bb[i].PhysicalButton;
            if ((uint)idx < (uint)raw.Buttons.Length && raw.Buttons[idx])
                buttons |= bb[i].Target;
        }

        var hb = _hats;
        for (int i = 0; i < hb.Length; i++)
        {
            int idx = hb[i].Hat;
            if ((uint)idx < (uint)raw.Hats.Length && (raw.Hats[idx] & (byte)hb[i].Direction) != 0)
                buttons |= hb[i].Target;
        }

        state.Buttons = buttons;

        var ab = _axes;
        for (int i = 0; i < ab.Length; i++)
        {
            int idx = ab[i].PhysicalAxis;
            if ((uint)idx >= (uint)raw.Axes.Length) continue;

            var binding = ab[i];
            float v = RawAxisCalibration.Normalize(raw.Axes[idx], binding.Calibration);

            var ch = binding.Target;
            if (ch is AxisChannel.LeftTrigger or AxisChannel.RightTrigger)
            {
                float trigger = binding.Calibration switch
                {
                    RawAxisCalibrationMode.LegacySigned or RawAxisCalibrationMode.FullSignedRange => v * 0.5f + 0.5f,
                    RawAxisCalibrationMode.NegativeHalf => -v,
                    _ => v,
                };
                if (binding.Invert) trigger = 1f - trigger;
                state.SetAxis(ch, Math.Clamp(trigger, 0f, 1f));
            }
            else
            {
                if (binding.Calibration is RawAxisCalibrationMode.PositiveHalf or RawAxisCalibrationMode.RestAtMaximum)
                    v = Math.Abs(v);
                else if (binding.Calibration == RawAxisCalibrationMode.NegativeHalf)
                    v = -Math.Abs(v);
                if (binding.Invert) v = -v;
                state.SetAxis(ch, Math.Clamp(v, -1f, 1f));
            }
        }
    }
}
