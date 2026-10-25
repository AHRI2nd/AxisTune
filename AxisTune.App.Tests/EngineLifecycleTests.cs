using System.Collections.Concurrent;
using AxisTune.App.Services;
using AxisTune.Core.Controls;
using AxisTune.Input.Sdl;
using AxisTune.Output.HidHide;

namespace AxisTune.App.Tests;

public sealed class EngineLifecycleTests
{
    [Fact]
    public async Task EnableWithoutDevice_SelectionConnectsOutput()
    {
        var input = new FakeInput();
        var output = new FakeOutput();
        using var engine = CreateEngine(input, output);
        engine.Start();
        Assert.True(SpinWait.SpinUntil(() => input.Initialized, TimeSpan.FromSeconds(2)));

        engine.RequestSetEnabled(true);
        Assert.True(SpinWait.SpinUntil(() => engine.RequestedEnabled, TimeSpan.FromSeconds(2)));
        Assert.False(output.IsConnected);

        var selected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.RequestSelectDevice(1, "Test pad", true, ok => selected.TrySetResult(ok));
        Assert.True(await selected.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(SpinWait.SpinUntil(() => output.IsConnected, TimeSpan.FromSeconds(2)));
        Assert.True(SpinWait.SpinUntil(() => engine.Status.OutputConnected, TimeSpan.FromSeconds(2)));
        Assert.True(engine.Status.RequestedEnabled);
        Assert.True(engine.Stop(TimeSpan.FromSeconds(2)).Status == EngineStopStatus.Completed);
    }

    [Fact]
    public void InitializeFailure_AllowsRetry()
    {
        var input = new FakeInput { InitializationFailuresRemaining = 1 };
        using var engine = CreateEngine(input, new FakeOutput());

        engine.Start();
        Assert.True(SpinWait.SpinUntil(() => engine.Status.Failure is not null, TimeSpan.FromSeconds(2)));
        Assert.True(SpinWait.SpinUntil(() => !engine.IsRunning, TimeSpan.FromSeconds(2)));

        engine.Start();
        Assert.True(SpinWait.SpinUntil(() => input.Initialized && engine.IsRunning, TimeSpan.FromSeconds(2)));
        Assert.True(engine.Stop(TimeSpan.FromSeconds(2)).Status == EngineStopStatus.Completed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOrSubmitFailure_ReleasesResources(bool failOnSubmit)
    {
        var input = new FakeInput { ThrowOnRead = !failOnSubmit, BlockRead = true };
        var output = new FakeOutput { ThrowOnSubmit = failOnSubmit };
        var hide = new FakeHide();
        using var engine = CreateEngine(input, output, hide);
        StartSelectedAndEnabled(engine, input, output);
        input.ReleaseRead.Set();

        Assert.True(SpinWait.SpinUntil(() => !engine.IsRunning, TimeSpan.FromSeconds(2)));
        Assert.True(output.DisconnectCount > 0);
        Assert.True(hide.RestoreCount > 0);
        Assert.True(input.DisposeCount > 0);
        Assert.NotNull(engine.Status.Failure);
    }

    [Fact]
    public async Task ConnectPartialFailure_DisposesClient()
    {
        var input = new FakeInput();
        var output = new FakeOutput { ThrowAfterConnect = true };
        using var engine = CreateEngine(input, output);
        engine.Start();
        Assert.True(SpinWait.SpinUntil(() => input.Initialized, TimeSpan.FromSeconds(2)));
        var selected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.RequestSelectDevice(1, "Test pad", true, ok => selected.TrySetResult(ok));
        _ = await selected.Task.WaitAsync(TimeSpan.FromSeconds(2));
        engine.RequestSetEnabled(true);

        Assert.True(SpinWait.SpinUntil(() => output.DisconnectCount > 0, TimeSpan.FromSeconds(2)));
        Assert.False(output.IsConnected);
        Assert.False(engine.Status.OutputConnected);
        engine.Stop(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void StopTimeout_PreservesThreadAndWake()
    {
        var input = new FakeInput { BlockFirstUpdate = true };
        using var engine = CreateEngine(input, new FakeOutput());
        engine.Start();
        Assert.True(input.UpdateEntered.Wait(TimeSpan.FromSeconds(2)));

        var timedOut = engine.Stop(TimeSpan.FromMilliseconds(10));
        Assert.Equal(EngineStopStatus.TimedOut, timedOut.Status);
        Assert.Throws<InvalidOperationException>(() => engine.Start());

        input.ReleaseUpdate.Set();
        Assert.Equal(EngineStopStatus.Completed, engine.Stop(TimeSpan.FromSeconds(2)).Status);
    }

    [Fact]
    public void Shutdown_ReportsPendingHidHideRecovery()
    {
        var input = new FakeInput();
        var hide = new FakeHide { RestoreResult = new RecoveryResult(false, 1, "recovery pending") };
        using var engine = CreateEngine(input, new FakeOutput(), hide);
        engine.Start();

        var stop = engine.Stop(TimeSpan.FromSeconds(2));

        Assert.Equal(EngineStopStatus.Completed, stop.Status);
        Assert.Contains("recovery pending", engine.Status.Failure);
        Assert.True(engine.Status.HidHideActive);
    }

    [Fact]
    public void SelectedDeviceRemoval_DisconnectsOutputAndPreservesEnableRequest()
    {
        var input = new FakeInput();
        var output = new FakeOutput();
        var hide = new FakeHide();
        using var engine = CreateEngine(input, output, hide);
        StartSelectedAndEnabled(engine, input, output);

        input.ReportDeviceEvents(selectedRemoved: true);

        Assert.True(SpinWait.SpinUntil(() => engine.Status.State == EngineState.NoDevice, TimeSpan.FromSeconds(2)));
        Assert.True(engine.Status.RequestedEnabled);
        Assert.False(engine.Status.OutputConnected);
        Assert.False(output.IsConnected);
        Assert.True(input.CloseDeviceCount > 0);
        Assert.True(hide.RestoreCount > 0);
    }

    [Fact]
    public void OldRumbleCallback_AfterDisableDoesNotReachNewInputLifetime()
    {
        var input = new FakeInput();
        var output = new FakeOutput();
        using var engine = CreateEngine(input, output);
        StartSelectedAndEnabled(engine, input, output);
        var staleCallback = output.CaptureRumbleCallback();

        engine.RequestSetEnabled(false);
        Assert.True(SpinWait.SpinUntil(() => !engine.Status.RequestedEnabled && !output.IsConnected, TimeSpan.FromSeconds(2)));
        while (input.RumbleCommands.TryDequeue(out _)) { }

        staleCallback?.Invoke(255, 255);
        Assert.False(SpinWait.SpinUntil(
            () => input.RumbleCommands.Any(command => command.Low != 0 || command.High != 0),
            TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public async Task OldCaptureCancel_DoesNotCancelNewTicket()
    {
        var input = new FakeInput();
        using var engine = CreateEngine(input, new FakeOutput());
        engine.Start();
        Assert.True(SpinWait.SpinUntil(() => input.Initialized, TimeSpan.FromSeconds(2)));

        var selected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.RequestSelectDevice(1, "Raw pad", false, ok => selected.TrySetResult(ok));
        Assert.True(await selected.Task.WaitAsync(TimeSpan.FromSeconds(2)));

        var firstTicket = new CaptureTicket(100);
        var secondTicket = new CaptureTicket(101);
        var first = new TaskCompletionSource<CaptureCompletion>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<CaptureCompletion>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.RequestCaptureInput(firstTicket, completion => first.TrySetResult(completion));
        Assert.True(SpinWait.SpinUntil(() => input.RawReadCount > 0, TimeSpan.FromSeconds(2)));
        engine.RequestCaptureInput(secondTicket, completion => second.TrySetResult(completion));
        Assert.Equal(CaptureEndReason.Replaced, (await first.Task.WaitAsync(TimeSpan.FromSeconds(2))).EndReason);

        engine.RequestCancelCapture(firstTicket); // A late cancel from the first UI request.
        engine.RequestCancelCapture(secondTicket);
        var secondCompletion = await second.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(secondTicket, secondCompletion.Ticket);
        Assert.Equal(CaptureEndReason.Cancelled, secondCompletion.EndReason);

        Assert.Equal(EngineStopStatus.Completed, engine.Stop(TimeSpan.FromSeconds(2)).Status);
    }

    private static TuningEngine CreateEngine(FakeInput input, FakeOutput output, FakeHide? hide = null)
        => new(new EngineDependencies(input, output, hide ?? new FakeHide(), static () => { }, static () => { }));

    private static void StartSelectedAndEnabled(TuningEngine engine, FakeInput input, FakeOutput output)
    {
        engine.Start();
        Assert.True(SpinWait.SpinUntil(() => input.Initialized, TimeSpan.FromSeconds(2)));
        var selected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.RequestSelectDevice(1, "Test pad", true, ok => selected.TrySetResult(ok));
        Assert.True(selected.Task.Wait(TimeSpan.FromSeconds(2)));
        engine.RequestSetEnabled(true);
        Assert.True(SpinWait.SpinUntil(() => output.IsConnected, TimeSpan.FromSeconds(2)));
    }

    private sealed class FakeInput : IEngineInput
    {
        private int _initializedOnce;
        private int _updatedOnce;
        private bool _open;
        private bool _joystick;
        private int _rawReadCount;
        private int _nextDeviceEvents;

        public int InitializationFailuresRemaining { get; set; }
        public bool ThrowOnRead { get; set; }
        public bool BlockRead { get; set; }
        public bool BlockFirstUpdate { get; set; }
        public bool Initialized { get; private set; }
        public int DisposeCount { get; private set; }
        public ManualResetEventSlim UpdateEntered { get; } = new(false);
        public ManualResetEventSlim ReleaseUpdate { get; } = new(false);
        public ManualResetEventSlim ReleaseRead { get; } = new(false);
        public ConcurrentQueue<(ushort Low, ushort High)> RumbleCommands { get; } = new();
        public int CloseDeviceCount { get; private set; }
        public bool HasOpenDevice => _open;
        public bool HasOpenJoystick => _open && _joystick;
        public int RawReadCount => Volatile.Read(ref _rawReadCount);

        public bool Initialize()
        {
            if (InitializationFailuresRemaining > 0)
            {
                InitializationFailuresRemaining--;
                return false;
            }
            Interlocked.Exchange(ref _initializedOnce, 1);
            Initialized = true;
            return true;
        }

        public void Update()
        {
            if (BlockFirstUpdate && Interlocked.Exchange(ref _updatedOnce, 1) == 0)
            {
                UpdateEntered.Set();
                ReleaseUpdate.Wait();
            }
        }

        public DeviceEventBatch PollDeviceEvents(uint selectedInstanceId)
        {
            int events = Interlocked.Exchange(ref _nextDeviceEvents, 0);
            return new((events & 1) != 0, (events & 2) != 0);
        }
        public void ReportDeviceEvents(bool selectedRemoved)
            => Interlocked.Exchange(ref _nextDeviceEvents, selectedRemoved ? 3 : 1);
        public IReadOnlyList<DetectedGamepad> EnumerateControllers() => [];
        public bool OpenGamepad(uint instanceId) { _open = true; _joystick = false; return true; }
        public bool OpenJoystick(uint instanceId) { _open = true; _joystick = true; return true; }
        public void CloseDevice() { CloseDeviceCount++; _open = false; _joystick = false; }
        public bool ReadState(ref XboxOutputState state)
        {
            if (BlockRead) ReleaseRead.Wait();
            if (ThrowOnRead) throw new InvalidOperationException("read fault");
            return true;
        }
        public bool ReadRawState(RawJoystickState state) { Interlocked.Increment(ref _rawReadCount); return true; }
        public string? GetOpenDevicePath() => @"\\?\HID#TEST";
        public HideTargetResolution ResolveHideTargets(bool isXInput)
            => isXInput
                ? new HideTargetResolution(HideTargetStatus.Unsupported, [])
                : new HideTargetResolution(HideTargetStatus.Supported, ["HID\\TEST\\COL01"]);
        public void SendRumble(ushort lowFrequency, ushort highFrequency) => RumbleCommands.Enqueue((lowFrequency, highFrequency));
        public void Dispose() { DisposeCount++; Initialized = false; _open = false; _joystick = false; }
    }

    private sealed class FakeOutput : IEngineOutput
    {
        public event Action<byte, byte>? RumbleReceived;
        public bool IsConnected { get; private set; }
        public bool ThrowAfterConnect { get; set; }
        public bool ThrowOnSubmit { get; set; }
        public int DisconnectCount { get; private set; }
        public Action<byte, byte>? CaptureRumbleCallback() => RumbleReceived;
        public void Connect()
        {
            IsConnected = true;
            if (ThrowAfterConnect) throw new InvalidOperationException("connect fault");
        }
        public void Submit(in XboxOutputState state)
        {
            if (ThrowOnSubmit) throw new InvalidOperationException("submit fault");
        }
        public int? TryGetUserIndex() => 0;
        public void Disconnect() { DisconnectCount++; IsConnected = false; }
        public void RaiseRumble(byte large, byte small) => RumbleReceived?.Invoke(large, small);
    }

    private sealed class FakeHide : IEngineHideController
    {
        public bool IsInstalled => true;
        public bool IsHiding { get; private set; }
        public int RestoreCount { get; private set; }
        public RecoveryResult Restore()
        {
            RestoreCount++;
            if (RestoreResult.Completed) IsHiding = false;
            else IsHiding = true;
            return RestoreResult;
        }
        public RecoveryResult RestoreResult { get; set; } = RecoveryResult.Success;
        public HideApplyResult ConfigureHide(string executablePath, HideTargetResolution resolution)
        {
            IsHiding = resolution.Status == HideTargetStatus.Supported && resolution.InstanceIds.Count > 0;
            return IsHiding ? new HideApplyResult(HideApplyStatus.Configured) : new HideApplyResult(HideApplyStatus.Unsupported);
        }
    }
}
