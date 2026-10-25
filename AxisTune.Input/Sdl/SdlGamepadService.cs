using AxisTune.Core.Controls;
using SDL;
using static SDL.SDL3;

namespace AxisTune.Input.Sdl;

/// <summary>
/// SDL3 기반 물리 컨트롤러 입력 서비스. 장치 열거·자동 분류, 단일 장치 열기,
/// 매 틱 상태 읽기(정규화), 물리 장치로의 진동 출력을 담당한다.
///
/// 스레드 안전성: <see cref="Initialize"/>·<see cref="ReadState"/>·<see cref="SendRumble"/>는
/// 동일한 입력 스레드에서 호출하는 것을 전제로 한다(SDL 조이스틱 API는 단일 스레드 사용 권장).
/// 진동 콜백이 다른 스레드에서 올 수 있으므로 <see cref="SendRumble"/>만 내부 락으로 보호한다.
/// </summary>
public sealed unsafe class SdlGamepadService : IDisposable
{
    // SDL 축 정수값(-32768..32767, 트리거 0..32767)을 정규화하기 위한 역수.
    private const float AxisScale = 1f / 32767f;

    // (SDL 버튼, 논리 Xbox 버튼) 매핑 테이블. 정적·불변이라 hot path에서 공유.
    private static readonly (SDL_GamepadButton Sdl, XboxButton Xbox)[] ButtonMap =
    {
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, XboxButton.A),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, XboxButton.B),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, XboxButton.X),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, XboxButton.Y),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, XboxButton.Back),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, XboxButton.Start),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, XboxButton.Guide),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK, XboxButton.LeftThumb),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK, XboxButton.RightThumb),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, XboxButton.LeftShoulder),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, XboxButton.RightShoulder),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, XboxButton.DpadUp),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, XboxButton.DpadDown),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, XboxButton.DpadLeft),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, XboxButton.DpadRight),
    };

    private static readonly SDL_EventType[] DisabledJoystickEvents =
    [
        SDL_EventType.SDL_EVENT_JOYSTICK_AXIS_MOTION,
        SDL_EventType.SDL_EVENT_JOYSTICK_BALL_MOTION,
        SDL_EventType.SDL_EVENT_JOYSTICK_BATTERY_UPDATED,
        SDL_EventType.SDL_EVENT_JOYSTICK_BUTTON_DOWN,
        SDL_EventType.SDL_EVENT_JOYSTICK_BUTTON_UP,
        SDL_EventType.SDL_EVENT_JOYSTICK_HAT_MOTION,
        SDL_EventType.SDL_EVENT_JOYSTICK_UPDATE_COMPLETE,
    ];

    private static readonly SDL_EventType[] DisabledGamepadEvents =
    [
        SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION,
        SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN,
        SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP,
        SDL_EventType.SDL_EVENT_GAMEPAD_CAPSENSE_RELEASE,
        SDL_EventType.SDL_EVENT_GAMEPAD_CAPSENSE_TOUCH,
        SDL_EventType.SDL_EVENT_GAMEPAD_REMAPPED,
        SDL_EventType.SDL_EVENT_GAMEPAD_SENSOR_UPDATE,
        SDL_EventType.SDL_EVENT_GAMEPAD_STEAM_HANDLE_UPDATED,
        SDL_EventType.SDL_EVENT_GAMEPAD_TOUCHPAD_DOWN,
        SDL_EventType.SDL_EVENT_GAMEPAD_TOUCHPAD_MOTION,
        SDL_EventType.SDL_EVENT_GAMEPAD_TOUCHPAD_UP,
        SDL_EventType.SDL_EVENT_GAMEPAD_UPDATE_COMPLETE,
    ];

    private readonly object _rumbleSync = new();
    private SDL_Gamepad* _gamepad;
    private SDL_Joystick* _joystick;
    private uint _openInstanceId;
    private bool _initialized;

    public bool IsInitialized => _initialized;
    public uint OpenInstanceId => _openInstanceId;

    /// <summary>게임패드 또는 raw 조이스틱 중 하나라도 열려 있는지.</summary>
    public bool HasOpenDevice => _gamepad is not null || _joystick is not null;

    /// <summary>게임패드(자동 매핑) 모드로 열려 있는지.</summary>
    public bool HasOpenGamepad => _gamepad is not null;

    /// <summary>raw 조이스틱(수동 매핑) 모드로 열려 있는지.</summary>
    public bool HasOpenJoystick => _joystick is not null;

    /// <summary>SDL을 게임패드 모드로 초기화. 입력 스레드에서 1회 호출.</summary>
    public bool Initialize()
    {
        if (_initialized) return true;

        // 힌트는 SDL_Init 이전에 설정해야 적용된다.
        // - 백그라운드 입력: 앱이 비포커스(게임이 포커스)일 때도 입력을 받기 위해 필수.
        SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
        // - DualSense 등에서 풀 진동/확장 리포트 활성화.
        SDL_SetHint(SDL_HINT_JOYSTICK_ENHANCED_REPORTS, "1");
        // - Joy-Con 한 쌍을 하나의 게임패드로 결합.
        SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_COMBINE_JOY_CONS, "1");

        if (!SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD))
            return false;

        foreach (var eventType in DisabledJoystickEvents)
            SDL_SetEventEnabled(eventType, false);
        foreach (var eventType in DisabledGamepadEvents)
            SDL_SetEventEnabled(eventType, false);
        SDL_SetEventEnabled(SDL_EventType.SDL_EVENT_JOYSTICK_ADDED, true);
        SDL_SetEventEnabled(SDL_EventType.SDL_EVENT_JOYSTICK_REMOVED, true);
        SDL_SetEventEnabled(SDL_EventType.SDL_EVENT_GAMEPAD_ADDED, true);
        SDL_SetEventEnabled(SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED, true);
        SDL_FlushEvents(SDL_EventType.SDL_EVENT_JOYSTICK_ADDED, SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED);

        _initialized = true;
        return true;
    }

    /// <summary>SDL 내부 상태/이벤트를 갱신. 폴링 루프 매 틱 시작에 호출.</summary>
    public void Update()
    {
        SDL_UpdateGamepads();
        SDL_UpdateJoysticks();
    }

    /// <summary>Drain only the coalescible add/remove notifications; input events are disabled.</summary>
    public DeviceEventBatch PollDeviceEvents(uint selectedInstanceId)
    {
        bool changed = false;
        bool selectedRemoved = false;
        SDL_Event evt = default;
        while (SDL_PollEvent(&evt))
        {
            var type = (SDL_EventType)evt.type;
            switch (type)
            {
                case SDL_EventType.SDL_EVENT_JOYSTICK_ADDED:
                case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
                    changed = true;
                    break;
                case SDL_EventType.SDL_EVENT_JOYSTICK_REMOVED:
                    changed = true;
                    selectedRemoved |= selectedInstanceId != 0 && (uint)evt.jdevice.which == selectedInstanceId;
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                    changed = true;
                    selectedRemoved |= selectedInstanceId != 0 && (uint)evt.gdevice.which == selectedInstanceId;
                    break;
            }
        }

        return new DeviceEventBatch(changed, selectedRemoved);
    }

    /// <summary>
    /// 연결된 모든 컨트롤러를 반환(게임패드 + 미인식 조이스틱). 미인식 장치는
    /// <see cref="DetectedGamepad.IsGamepad"/>=false로 표시되어 수동 매핑 대상이 된다.
    /// DevicePath는 이 열거 단계에서만 조회되며 실시간 입력 틱에서는 PnP 조회를 하지 않는다.
    /// </summary>
    public IReadOnlyList<DetectedGamepad> EnumerateControllers()
    {
        var result = new List<DetectedGamepad>();
        using var ids = SDL_GetJoysticks();
        if (ids is null) return result;
        for (int i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            uint instanceId = (uint)id;
            bool isGamepad = SDL_IsGamepad(id);
            ushort vendor = SDL_GetJoystickVendorForID(id);
            ushort product = SDL_GetJoystickProductForID(id);
            var kind = isGamepad ? MapKind(SDL_GetGamepadTypeForID(id)) : GamepadKind.Unknown;
            string name = (isGamepad ? SDL_GetGamepadNameForID(id) : SDL_GetJoystickNameForID(id)) ?? "Unknown";
            string? devicePath = SDL_GetJoystickPathForID(id);

            result.Add(new DetectedGamepad(instanceId, name, kind, vendor, product, isGamepad, devicePath));
        }
        return result;
    }

    /// <summary>지정 장치를 입력원으로 연다(기존 장치는 닫는다).</summary>
    public bool OpenGamepad(uint instanceId)
    {
        CloseAll();
        var gp = SDL_OpenGamepad((SDL_JoystickID)instanceId);
        if (gp is null) return false;
        _gamepad = gp;
        _openInstanceId = instanceId;
        return true;
    }

    /// <summary>열린 장치의 현재 상태를 정규화하여 채운다(hot path). 장치 없으면 false.</summary>
    public bool ReadState(ref XboxOutputState state)
    {
        var gp = _gamepad;
        if (gp is null) return false;

        state.LeftStickX = Norm(SDL_GetGamepadAxis(gp, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX));
        // SDL은 아래쪽이 양수 → up = +1 규약에 맞춰 부호 반전.
        state.LeftStickY = -Norm(SDL_GetGamepadAxis(gp, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY));
        state.RightStickX = Norm(SDL_GetGamepadAxis(gp, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX));
        state.RightStickY = -Norm(SDL_GetGamepadAxis(gp, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY));
        state.LeftTrigger = NormTrigger(SDL_GetGamepadAxis(gp, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER));
        state.RightTrigger = NormTrigger(SDL_GetGamepadAxis(gp, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER));

        XboxButton buttons = XboxButton.None;
        var map = ButtonMap;
        for (int i = 0; i < map.Length; i++)
        {
            if (SDL_GetGamepadButton(gp, map[i].Sdl))
                buttons |= map[i].Xbox;
        }
        state.Buttons = buttons;
        return true;
    }

    /// <summary>지정 장치를 raw 조이스틱(수동 매핑) 모드로 연다. 기존 장치는 닫는다.</summary>
    public bool OpenJoystick(uint instanceId)
    {
        CloseAll();
        var js = SDL_OpenJoystick((SDL_JoystickID)instanceId);
        if (js is null) return false;
        _joystick = js;
        _openInstanceId = instanceId;
        return true;
    }

    /// <summary>열린 raw 조이스틱의 축/버튼/햇을 읽어 채운다(hot path). 장치 없으면 false.</summary>
    public bool ReadRawState(RawJoystickState state)
    {
        var js = _joystick;
        if (js is null) return false;

        int axes = SDL_GetNumJoystickAxes(js);
        int buttons = SDL_GetNumJoystickButtons(js);
        int hats = SDL_GetNumJoystickHats(js);
        state.EnsureSize(axes, buttons, hats);

        for (int i = 0; i < axes; i++)
            state.Axes[i] = SDL_GetJoystickAxis(js, i);
        for (int i = 0; i < buttons; i++)
            state.Buttons[i] = SDL_GetJoystickButton(js, i);
        for (int i = 0; i < hats; i++)
            state.Hats[i] = SDL_GetJoystickHat(js, i);
        return true;
    }

    /// <summary>열린 장치의 HID 인터페이스 경로(symbolic link)를 반환. HidHide 숨김 대상 해석에 사용.</summary>
    public string? GetOpenDevicePath()
    {
        if (_gamepad is not null) return SDL_GetGamepadPath(_gamepad);
        if (_joystick is not null) return SDL_GetJoystickPath(_joystick);
        return null;
    }

    /// <summary>열린 물리 장치에 진동을 전달한다(게임→가상→물리 왕복의 마지막 단계).</summary>
    public void SendRumble(ushort lowFrequency, ushort highFrequency, uint durationMs = 0)
    {
        lock (_rumbleSync)
        {
            uint dur = durationMs == 0 ? 0xFFFFFFFFu : durationMs;
            // durationMs=0은 다음 진동 명령까지 무한 지속(우리는 매 변화 시 갱신).
            if (_gamepad is not null)
                SDL_RumbleGamepad(_gamepad, lowFrequency, highFrequency, dur);
            else if (_joystick is not null)
                SDL_RumbleJoystick(_joystick, lowFrequency, highFrequency, dur);
        }
    }

    public void CloseGamepad()
    {
        lock (_rumbleSync)
        {
            if (_gamepad is not null)
            {
                SDL_CloseGamepad(_gamepad);
                _gamepad = null;
            }
            if (_joystick is null)
                _openInstanceId = 0;
        }
    }

    public void CloseJoystick()
    {
        lock (_rumbleSync)
        {
            if (_joystick is not null)
            {
                SDL_CloseJoystick(_joystick);
                _joystick = null;
            }
            if (_gamepad is null)
                _openInstanceId = 0;
        }
    }

    /// <summary>열린 장치를 모두 닫는다.</summary>
    public void CloseAll()
    {
        CloseGamepad();
        CloseJoystick();
    }

    public void CloseDevice() => CloseAll();

    private static float Norm(short v)
    {
        float n = v * AxisScale;
        return n < -1f ? -1f : (n > 1f ? 1f : n);
    }

    private static float NormTrigger(short v)
    {
        if (v <= 0) return 0f;
        float n = v * AxisScale;
        return n > 1f ? 1f : n;
    }

    private static GamepadKind MapKind(SDL_GamepadType type) => type switch
    {
        SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOX360 or SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOXONE
            => GamepadKind.Xbox,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4
            or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5
            => GamepadKind.PlayStation,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO
            => GamepadKind.SwitchPro,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR
            => GamepadKind.JoyconPair,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT
            or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT
            => GamepadKind.JoyconSingle,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_STANDARD
            => GamepadKind.Standard,
        _ => GamepadKind.Unknown,
    };

    public void Dispose()
    {
        CloseAll();
        if (_initialized)
        {
            SDL_Quit();
            _initialized = false;
        }
    }
}
