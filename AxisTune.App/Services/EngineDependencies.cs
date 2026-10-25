using AxisTune.Core.Controls;
using AxisTune.Input.Sdl;
using AxisTune.Output.HidHide;
using AxisTune.Output.ViGem;

namespace AxisTune.App.Services;

/// <summary>SDL-backed input boundary owned exclusively by the engine thread.</summary>
public interface IEngineInput : IDisposable
{
    bool Initialize();
    bool HasOpenDevice { get; }
    bool HasOpenJoystick { get; }
    void Update();
    DeviceEventBatch PollDeviceEvents(uint selectedInstanceId);
    IReadOnlyList<DetectedGamepad> EnumerateControllers();
    bool OpenGamepad(uint instanceId);
    bool OpenJoystick(uint instanceId);
    void CloseDevice();
    bool ReadState(ref XboxOutputState state);
    bool ReadRawState(RawJoystickState state);
    string? GetOpenDevicePath();
    HideTargetResolution ResolveHideTargets(bool isXInput);
    void SendRumble(ushort lowFrequency, ushort highFrequency);
}

/// <summary>Virtual output boundary; implementations must release partial connections on failure.</summary>
public interface IEngineOutput
{
    event Action<byte, byte>? RumbleReceived;
    bool IsConnected { get; }
    void Connect();
    void Submit(in XboxOutputState state);
    int? TryGetUserIndex();
    void Disconnect();
}

/// <summary>HidHide operations invoked only by the engine thread.</summary>
public interface IEngineHideController
{
    bool IsInstalled { get; }
    bool IsHiding { get; }
    RecoveryResult Restore();
    HideApplyResult ConfigureHide(string executablePath, HideTargetResolution resolution);
}

/// <summary>Injectable native/service boundaries for deterministic engine lifecycle tests.</summary>
public sealed class EngineDependencies
{
    public EngineDependencies(
        IEngineInput input,
        IEngineOutput output,
        IEngineHideController hideController,
        Action beginNativeTiming,
        Action endNativeTiming)
    {
        Input = input ?? throw new ArgumentNullException(nameof(input));
        Output = output ?? throw new ArgumentNullException(nameof(output));
        HideController = hideController ?? throw new ArgumentNullException(nameof(hideController));
        BeginNativeTiming = beginNativeTiming ?? throw new ArgumentNullException(nameof(beginNativeTiming));
        EndNativeTiming = endNativeTiming ?? throw new ArgumentNullException(nameof(endNativeTiming));
    }

    public IEngineInput Input { get; }
    public IEngineOutput Output { get; }
    public IEngineHideController HideController { get; }
    public Action BeginNativeTiming { get; }
    public Action EndNativeTiming { get; }

    public static EngineDependencies CreateProduction()
        => new(new SdlEngineInput(), new VirtualEngineOutput(), new HidHideEngineController(),
            static () => NativeTiming.Begin(), static () => NativeTiming.End());
}

internal sealed class SdlEngineInput : IEngineInput
{
    private readonly SdlGamepadService _service = new();
    public bool Initialize() => _service.Initialize();
    public bool HasOpenDevice => _service.HasOpenDevice;
    public bool HasOpenJoystick => _service.HasOpenJoystick;
    public void Update() => _service.Update();
    public DeviceEventBatch PollDeviceEvents(uint selectedInstanceId) => _service.PollDeviceEvents(selectedInstanceId);
    public IReadOnlyList<DetectedGamepad> EnumerateControllers()
        => _service.EnumerateControllers()
            .Select(static pad => pad with { IsVirtual = DeviceLocator.IsViGEmVirtualDevice(pad.DevicePath) })
            .Where(static pad => !pad.IsVirtual)
            .ToArray();
    public bool OpenGamepad(uint instanceId) => _service.OpenGamepad(instanceId);
    public bool OpenJoystick(uint instanceId) => _service.OpenJoystick(instanceId);
    public void CloseDevice() => _service.CloseDevice();
    public bool ReadState(ref XboxOutputState state) => _service.ReadState(ref state);
    public bool ReadRawState(RawJoystickState state) => _service.ReadRawState(state);
    public string? GetOpenDevicePath() => _service.GetOpenDevicePath();
    public HideTargetResolution ResolveHideTargets(bool isXInput)
        => DeviceLocator.ResolveHideTargets(_service.GetOpenDevicePath(), isXInput);
    public void SendRumble(ushort lowFrequency, ushort highFrequency) => _service.SendRumble(lowFrequency, highFrequency);
    public void Dispose() => _service.Dispose();
}

internal sealed class VirtualEngineOutput : IEngineOutput
{
    private readonly VirtualXboxController _controller = new();
    public VirtualEngineOutput() => _controller.RumbleReceived += ForwardRumble;
    public event Action<byte, byte>? RumbleReceived;
    public bool IsConnected => _controller.IsConnected;
    public void Connect() => _controller.Connect();
    public void Submit(in XboxOutputState state) => _controller.Submit(state);
    public int? TryGetUserIndex() => _controller.TryGetUserIndex();
    public void Disconnect() => _controller.Disconnect();
    private void ForwardRumble(byte large, byte small) => RumbleReceived?.Invoke(large, small);
}

internal sealed class HidHideEngineController : IEngineHideController
{
    private readonly HidHideController _controller = new();
    public bool IsInstalled => _controller.IsInstalled;
    public bool IsHiding => _controller.IsHiding;
    public RecoveryResult Restore() => _controller.Restore();
    public HideApplyResult ConfigureHide(string executablePath, HideTargetResolution resolution)
        => _controller.ConfigureHide(executablePath, resolution);
}
