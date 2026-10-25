using AxisTune.App.Services;
using AxisTune.Core.Controls;
using AxisTune.Input.Sdl;
using AxisTune.Output.HidHide;

namespace AxisTune.App.Tests;

public sealed class HideOutputPolicyTests
{
    [Fact]
    public void HideConfigurationFailure_KeepsVirtualOutputDisconnected()
    {
        var input = new TestInput();
        var output = new TestOutput();
        var hide = new TestHide { Result = new HideApplyResult(HideApplyStatus.Failed, "read-back mismatch") };
        using var engine = CreateEngine(input, output, hide);
        EnableForSelectedDevice(engine, input);

        Assert.True(SpinWait.SpinUntil(() => engine.Status.State == EngineState.HideUnavailable, TimeSpan.FromSeconds(2)));
        Assert.True(engine.Status.RequestedEnabled);
        Assert.False(engine.Status.OutputConnected);
        Assert.False(output.IsConnected);
        Assert.Equal(0, output.ConnectCount);
    }

    [Fact]
    public void VerifiedHideConfiguration_PrecedesVirtualConnection()
    {
        var events = new List<string>();
        var input = new TestInput();
        var output = new TestOutput(events);
        var hide = new TestHide(events) { Result = new HideApplyResult(HideApplyStatus.Configured) };
        using var engine = CreateEngine(input, output, hide);
        EnableForSelectedDevice(engine, input);

        Assert.True(SpinWait.SpinUntil(() => output.IsConnected, TimeSpan.FromSeconds(2)));
        Assert.True(engine.Status.OutputConnected);
        Assert.True(events.IndexOf("hide-configured") < events.IndexOf("output-connected"));
    }

    [Fact]
    public void XInputWithoutInventoryRelationship_LeavesVirtualOutputOff()
    {
        var input = new TestInput();
        var output = new TestOutput();
        var hide = new TestHide();
        using var engine = CreateEngine(input, output, hide);
        EnableForSelectedDevice(engine, input, isLikelyXInput: true);

        Assert.True(SpinWait.SpinUntil(() => engine.Status.State == EngineState.HideUnavailable, TimeSpan.FromSeconds(2)));
        Assert.False(output.IsConnected);
        Assert.False(engine.Status.OutputConnected);
    }

    [Fact]
    public void HideConfigurationFailure_ReportsPendingRecovery()
    {
        var input = new TestInput();
        var output = new TestOutput();
        var hide = new TestHide
        {
            Result = new HideApplyResult(HideApplyStatus.Failed, "target verification failed"),
            RestoreResult = new RecoveryResult(false, 1, "blocked entry remains")
        };
        using var engine = CreateEngine(input, output, hide);
        EnableForSelectedDevice(engine, input);

        Assert.True(SpinWait.SpinUntil(() => engine.Status.State == EngineState.HideUnavailable, TimeSpan.FromSeconds(2)));
        Assert.Contains("blocked entry remains", engine.Status.Failure);
        Assert.True(engine.Status.HidHideActive);
        Assert.False(engine.Status.OutputConnected);
    }

    [Fact]
    public void Disable_ReportsActualHideStateWhenRecoveryIsPending()
    {
        var input = new TestInput();
        var output = new TestOutput();
        var hide = new TestHide { Result = new HideApplyResult(HideApplyStatus.Configured) };
        using var engine = CreateEngine(input, output, hide);
        EnableForSelectedDevice(engine, input);
        Assert.True(SpinWait.SpinUntil(() => output.IsConnected, TimeSpan.FromSeconds(2)));
        hide.RestoreResult = new RecoveryResult(false, 1, "blocked entry remains");

        engine.RequestSetEnabled(false);

        Assert.True(SpinWait.SpinUntil(() => !engine.Status.RequestedEnabled, TimeSpan.FromSeconds(2)));
        Assert.False(engine.Status.OutputConnected);
        Assert.True(engine.Status.HidHideActive);
        Assert.Contains("blocked entry remains", engine.Status.Failure);
    }

    private static TuningEngine CreateEngine(TestInput input, TestOutput output, TestHide hide)
        => new(new EngineDependencies(input, output, hide, static () => { }, static () => { }));

    private static void EnableForSelectedDevice(TuningEngine engine, TestInput input, bool isLikelyXInput = false)
    {
        engine.Start();
        Assert.True(SpinWait.SpinUntil(() => input.Initialized, TimeSpan.FromSeconds(2)));
        var selected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.RequestSelectDevice(1, "Test pad", true, selected.SetResult, isLikelyXInput);
        Assert.True(selected.Task.Wait(TimeSpan.FromSeconds(2)));
        engine.RequestSetEnabled(true);
    }

    private sealed class TestInput : IEngineInput
    {
        public bool Initialized { get; private set; }
        public bool HasOpenDevice { get; private set; }
        public bool HasOpenJoystick => false;
        public bool Initialize() { Initialized = true; return true; }
        public void Update() { }
        public DeviceEventBatch PollDeviceEvents(uint selectedInstanceId) => default;
        public IReadOnlyList<DetectedGamepad> EnumerateControllers() => [];
        public bool OpenGamepad(uint instanceId) { HasOpenDevice = true; return true; }
        public bool OpenJoystick(uint instanceId) { HasOpenDevice = true; return true; }
        public void CloseDevice() => HasOpenDevice = false;
        public bool ReadState(ref XboxOutputState state) => true;
        public bool ReadRawState(RawJoystickState state) => true;
        public string? GetOpenDevicePath() => @"\\?\HID#TEST";
        public HideTargetResolution ResolveHideTargets(bool isXInput)
            => isXInput
                ? new HideTargetResolution(HideTargetStatus.Unsupported, [])
                : new HideTargetResolution(HideTargetStatus.Supported, ["HID\\TEST\\COL01"]);
        public void SendRumble(ushort lowFrequency, ushort highFrequency) { }
        public void Dispose() { Initialized = false; HasOpenDevice = false; }
    }

    private sealed class TestOutput(List<string>? events = null) : IEngineOutput
    {
        public event Action<byte, byte>? RumbleReceived;
        public bool IsConnected { get; private set; }
        public int ConnectCount { get; private set; }
        public void Connect() { ConnectCount++; IsConnected = true; events?.Add("output-connected"); }
        public void Submit(in XboxOutputState state) { }
        public int? TryGetUserIndex() => 0;
        public void Disconnect() => IsConnected = false;
        public void RaiseRumble(byte large, byte small) => RumbleReceived?.Invoke(large, small);
    }

    private sealed class TestHide(List<string>? events = null) : IEngineHideController
    {
        public HideApplyResult Result { get; set; } = new(HideApplyStatus.Unsupported);
        public RecoveryResult RestoreResult { get; set; } = RecoveryResult.Success;
        public bool IsInstalled => true;
        public bool IsHiding { get; private set; }
        public RecoveryResult Restore()
        {
            if (RestoreResult.Completed) IsHiding = false;
            else IsHiding = true;
            return RestoreResult;
        }
        public HideApplyResult ConfigureHide(string executablePath, HideTargetResolution resolution)
        {
            if (resolution.Status != HideTargetStatus.Supported)
                return new HideApplyResult(HideApplyStatus.Unsupported, resolution.Reason);
            if (Result.Status == HideApplyStatus.Configured)
            {
                IsHiding = true;
                events?.Add("hide-configured");
            }
            return Result;
        }
    }
}
