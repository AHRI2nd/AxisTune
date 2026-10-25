using System.Collections.Concurrent;
using System.Diagnostics;
using AxisTune.Core.Controls;
using AxisTune.Core.Profiles;
using AxisTune.Input.Sdl;
using AxisTune.Output.HidHide;
using AxisTune.Output.ViGem;

namespace AxisTune.App.Services;

/// <summary>
/// 입력→정제→출력 전체 파이프라인을 구동하는 오케스트레이터.
///
/// 모든 SDL 호출은 단일 전용 스레드(엔진 스레드)에서만 수행한다(SDL 조이스틱 API 제약).
/// UI 스레드의 요청은 명령 큐로 마샬링되어 엔진 스레드에서 실행된다. 진동 콜백(ViGEm)은
/// 임의 스레드에서 오므로 <see cref="Interlocked"/>로 모터값만 전달하고 적용은 엔진 스레드에서 한다.
///
/// hot path(입력 읽기→<see cref="ProcessingProfile.Apply"/>→가상 제출)는 할당이 없다.
/// </summary>
public sealed class TuningEngine : IDisposable
{
    private readonly EngineDependencies _dependencies;
    private readonly IEngineInput _sdl;
    private readonly IEngineOutput _virtual;
    private readonly IEngineHideController _hidHide;
    private readonly object _lifecycleSync = new();
    private readonly object _statusSync = new();

    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly ManualResetEventSlim _wake = new(false);

    private Thread? _thread;
    private volatile bool _running;
    private volatile bool _requestedEnabled;
    private volatile bool _driverMissing;
    private bool _disposed;
    private Exception? _threadFailure;
    private EngineStatus _status;

    // hot path에서 원자적으로 교체 가능한 불변 프로파일.
    private volatile ProcessingProfile _profile = ProcessingProfile.Passthrough();

    // 엔진 스레드 전용 상태.
    private uint _selectedDevice;
    private string? _selectedName;
    private bool _deviceIsGamepad = true;
    private bool _selectedLikelyXInput;
    private bool _selectedIsXInput;
    private bool _hideActive; // 원본이 실제로 다른 앱에 숨겨졌는지
    private bool _hideUnavailable;
    private string? _hideFailure;
    private uint _hideConfiguredDevice;
    private int _virtualUserIndex = -1; // 가상 패드의 XInput 슬롯(미보고 시 -1)
    private uint _loopTick;

    // 수동 매핑(null = 자동 게임패드 매핑). 원자적 교체.
    private volatile ControllerMapping? _mapping;
    private readonly RawJoystickState _rawState = new();

    // "눌러서 바인딩" 캡처(엔진 스레드 전용).
    private CaptureTicket? _captureTicket;
    private Action<CaptureCompletion>? _captureCallback;
    private RawJoystickState? _captureBaseline;

    // 진동 전달: 세대 토큰이 있는 단일 원자 슬롯, 콜백 경로에서도 할당하지 않는다.
    private readonly RumbleEpochMailbox _rumbleMailbox = new();
    private Action<byte, byte>? _rumbleHandler;

    // 실시간 프리뷰: 에디터가 열려 있을 때만 raw/processed를 발행(seqlock).
    private volatile bool _previewEnabled;
    private long _snapVersion;
    private XboxOutputState _snapRaw;
    private XboxOutputState _snapProcessed;

    /// <summary>상태 변경 알림(엔진 스레드에서 발생 — 구독자가 UI 스레드로 마샬링해야 함).</summary>
    public event Action<EngineStatus>? StatusChanged;
    public event Action<IReadOnlyList<DetectedGamepad>, bool>? DeviceListChanged;

    public TuningEngine() : this(EngineDependencies.CreateProduction()) { }

    public TuningEngine(EngineDependencies dependencies)
    {
        _dependencies = dependencies ?? throw new ArgumentNullException(nameof(dependencies));
        _sdl = dependencies.Input;
        _virtual = dependencies.Output;
        _hidHide = dependencies.HideController;
    }

    public bool IsEnabled => _requestedEnabled;
    public bool RequestedEnabled => _requestedEnabled;
    public bool IsRunning => _thread is { IsAlive: true };
    public EngineStatus Status { get { lock (_statusSync) return _status; } }

    /// <summary>실시간 프리뷰 발행 여부(튜닝 화면 표시 중에만 켜서 유휴 비용 절감).</summary>
    public bool PreviewEnabled
    {
        get => _previewEnabled;
        set { _previewEnabled = value; _wake.Set(); }
    }

    /// <summary>HidHide 드라이버 설치 여부(UI 안내용).</summary>
    public bool IsHidHideInstalled => _hidHide.IsInstalled;

    /// <summary>현재 처리 프로파일. 설정 시 다음 틱부터 적용(원자적 교체).</summary>
    public ProcessingProfile Profile
    {
        get => _profile;
        set => _profile = value ?? throw new ArgumentNullException(nameof(value));
    }

    public void Start()
    {
        lock (_lifecycleSync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread is { IsAlive: true })
                throw new InvalidOperationException("The engine worker is still running.");

            _running = true;
            _driverMissing = false;
            _threadFailure = null;
            _thread = new Thread(ThreadMain)
            {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = "AxisTune-Engine",
            };
            _thread.Start();
        }
    }

    public EngineStopResult Stop(TimeSpan timeout)
    {
        if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(timeout));

        Thread? thread;
        lock (_lifecycleSync)
        {
            thread = _thread;
            if (thread is null)
                return new EngineStopResult(EngineStopStatus.Completed);
            _running = false;
            try { _wake.Set(); }
            catch (ObjectDisposedException ex) { return new EngineStopResult(EngineStopStatus.Failed, ex.Message); }
        }

        try
        {
            if (!thread.Join(timeout))
                return new EngineStopResult(EngineStopStatus.TimedOut, "Engine worker did not stop before the timeout.");
        }
        catch (Exception ex)
        {
            return new EngineStopResult(EngineStopStatus.Failed, ex.Message);
        }

        lock (_lifecycleSync)
            if (ReferenceEquals(_thread, thread)) _thread = null;
        return new EngineStopResult(EngineStopStatus.Completed);
    }

    // ---- UI 스레드에서 호출하는 비동기 요청(명령 큐 경유) ----

    public void RequestEnumerate(Action<IReadOnlyList<DetectedGamepad>> callback)
        => Post(() => callback(_sdl.EnumerateControllers()));

    public void RequestSelectDevice(uint instanceId, string deviceName, bool isGamepad, Action<bool> callback, bool isLikelyXInput = false)
        => Post(() =>
        {
            if (_selectedDevice != instanceId)
            {
                CompleteCapture(CaptureEndReason.DeviceChanged);
                StopVirtualOutput();
                try { _hidHide.Restore(); } catch { }
                _hideActive = _hidHide.IsHiding;
            }
            _selectedDevice = instanceId;
            _selectedName = deviceName;
            _deviceIsGamepad = isGamepad;
            _selectedLikelyXInput = isLikelyXInput;
            _selectedIsXInput = isLikelyXInput;
            _hideConfiguredDevice = 0;
            bool ok = OpenSelectedInternal();
            ReconcileOutputState();
            callback(ok);
            RaiseStatus();
        });

    /// <summary>활성 매핑 교체. null = 자동 게임패드 매핑. 모드가 바뀌면 장치를 재오픈.</summary>
    public void RequestSetMapping(ControllerMapping? mapping)
        => Post(() =>
        {
            CompleteCapture(CaptureEndReason.MappingChanged);
            bool wasManual = _mapping is not null;
            _mapping = mapping;
            bool nowManual = mapping is not null;
            _selectedIsXInput = !nowManual && _selectedLikelyXInput;
            // 모드(게임패드↔조이스틱)가 달라지면 재오픈 필요.
            if (wasManual != nowManual && _selectedDevice != 0)
            {
                StopVirtualOutput();
                OpenSelectedInternal();
                _hideConfiguredDevice = 0;
                ReconcileOutputState();
            }
            RaiseStatus();
        });

    /// <summary>"눌러서 바인딩": 다음으로 작동되는 물리 입력을 한 번 캡처해 콜백으로 보고.</summary>
    public void RequestCaptureInput(CaptureTicket ticket, Action<CaptureCompletion> onResult)
        => Post(() =>
        {
            ArgumentNullException.ThrowIfNull(onResult);
            CompleteCapture(CaptureEndReason.Replaced);
            if (!_sdl.HasOpenJoystick)
            {
                onResult(new CaptureCompletion(ticket, null, CaptureEndReason.NoDevice));
                return;
            }
            // 기준선 스냅샷(현재 눌린 입력은 무시).
            if (!_sdl.ReadRawState(_rawState))
            {
                onResult(new CaptureCompletion(ticket, null, CaptureEndReason.NoDevice));
                return;
            }
            _captureBaseline = CopyRaw(_rawState);
            _captureTicket = ticket;
            _captureCallback = onResult;
        });

    public void RequestCancelCapture(CaptureTicket ticket)
        => Post(() =>
        {
            if (_captureTicket == ticket)
                CompleteCapture(CaptureEndReason.Cancelled);
        });

    public void RequestSetEnabled(bool enabled)
        => Post(() =>
        {
            if (enabled) EnableInternal();
            else
            {
                CompleteCapture(CaptureEndReason.MappingChanged);
                DisableInternal();
            }
        });

    /// <summary>현재 선택 장치를 적절한 모드(게임패드/조이스틱)로 연다(엔진 스레드).</summary>
    private bool OpenSelectedInternal()
    {
        if (_selectedDevice == 0) return false;
        bool manual = _mapping is not null || !_deviceIsGamepad;
        return manual
            ? _sdl.OpenJoystick(_selectedDevice)
            : _sdl.OpenGamepad(_selectedDevice);
    }

    private void Post(Action command)
    {
        _commands.Enqueue(command);
        _wake.Set();
    }

    // ---- 엔진 스레드 ----

    private void ThreadMain()
    {
        bool initialized = false;
        bool timingStarted = false;
        Exception? failure = null;
        try
        {
            if (!_sdl.Initialize())
                throw new InvalidOperationException("SDL initialization failed.");
            initialized = true;

            _dependencies.BeginNativeTiming();
            timingStarted = true;
            RaiseStatus();

            var raw = XboxOutputState.Empty;
            while (_running)
            {
                while (_commands.TryDequeue(out var cmd))
                {
                    try { cmd(); } catch { /* 명령 실패가 루프를 죽이지 않게 */ }
                }

                _sdl.Update();
                DeviceEventBatch deviceEvents = _sdl.PollDeviceEvents(_selectedDevice);
                if (deviceEvents.HasDeviceChanges)
                {
                    if (deviceEvents.SelectedDeviceRemoved)
                        HandleSelectedDeviceRemoved();
                    try { DeviceListChanged?.Invoke(_sdl.EnumerateControllers(), deviceEvents.SelectedDeviceRemoved); }
                    catch { }
                }
                ForwardPendingRumble();

                bool output = _requestedEnabled && _virtual.IsConnected;
                bool capturing = _captureCallback is not null;

                // 가상 패드 XInput 슬롯 조회(미보고 시 예외 → hot path 회피 위해 ~256틱마다만 시도).
                if (output && _virtualUserIndex < 0 && (++_loopTick & 0xFF) == 0)
                {
                    int? idx = _virtual.TryGetUserIndex();
                    if (idx is >= 0)
                    {
                        _virtualUserIndex = idx.Value;
                        RaiseStatus();
                    }
                }
                // 출력/프리뷰/캡처 중 하나라도 필요할 때만 입력을 읽는다(유휴 비용 절감).
                if (_sdl.HasOpenDevice && (output || _previewEnabled || capturing))
                {
                    raw = XboxOutputState.Empty;
                    bool got;
                    if (_sdl.HasOpenJoystick)
                    {
                        got = _sdl.ReadRawState(_rawState);
                        if (got)
                        {
                            if (capturing) TryCapture();
                            (_mapping ?? ControllerMapping.Empty).Apply(_rawState, ref raw);
                        }
                    }
                    else
                    {
                        got = _sdl.ReadState(ref raw);
                    }

                    if (got)
                    {
                        XboxOutputState processed = _profile.Apply(raw);
                        if (output) _virtual.Submit(processed);
                        if (_previewEnabled) PublishSnapshot(raw, processed);
                    }
                    Thread.Sleep(1); // ~1ms (NativeTiming으로 해상도 1ms 확보)
                }
                else
                {
                    // 유휴: CPU를 양보하고 명령/진동 신호를 기다린다.
                    _wake.Wait(15);
                    _wake.Reset();
                }
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            // Each cleanup is independent: one failing native call must not skip the rest.
            CompleteCapture(CaptureEndReason.Cancelled);
            _requestedEnabled = false;
            StopVirtualOutput();
            if (initialized)
                TryCleanup(() => _sdl.SendRumble(0, 0), ref failure);
            TryCleanup(_virtual.Disconnect, ref failure);
            RecoveryResult restore;
            try { restore = _hidHide.Restore(); }
            catch (Exception ex) { restore = new RecoveryResult(false, 1, ex.Message); }
            _hideActive = _hidHide.IsHiding;
            if (!restore.Completed)
                failure ??= new InvalidOperationException(restore.Failure ?? "HidHide recovery remains pending.");
            _virtualUserIndex = -1;
            if (timingStarted)
                TryCleanup(_dependencies.EndNativeTiming, ref failure);
            TryCleanup(_sdl.Dispose, ref failure);

            _threadFailure = failure;
            _running = false;
            RaiseStatus(failure?.Message);
        }
    }

    private static void TryCleanup(Action cleanup, ref Exception? failure)
    {
        try { cleanup(); }
        catch (Exception ex) { failure ??= ex; }
    }

    private void StartRumbleEpoch()
    {
        int epoch = _rumbleMailbox.BeginEpoch();
        Action<byte, byte> handler = (large, small) => _rumbleMailbox.Publish(epoch, large, small);
        _rumbleHandler = handler;
        _virtual.RumbleReceived += handler;
    }

    private void StopVirtualOutput()
    {
        _rumbleMailbox.BeginEpoch();
        if (_rumbleHandler is not null)
        {
            try { _virtual.RumbleReceived -= _rumbleHandler; } catch { }
            _rumbleHandler = null;
        }

        // Stop the physical motors before the input handle is closed or replaced.
        try { _sdl.SendRumble(0, 0); } catch { }
        if (_virtual.IsConnected)
        {
            try { _virtual.Submit(XboxOutputState.Empty); } catch { }
            try { _virtual.Disconnect(); } catch { }
        }
        _virtualUserIndex = -1;
    }

    private void HandleSelectedDeviceRemoved()
    {
        CompleteCapture(CaptureEndReason.DeviceChanged);
        StopVirtualOutput();
        RecoveryResult restore;
        try { restore = _hidHide.Restore(); }
        catch (Exception ex) { restore = new RecoveryResult(false, 1, ex.Message); }
        _hideActive = _hidHide.IsHiding;
        _hideFailure = restore.Completed ? null : restore.Failure ?? "HidHide recovery remains pending.";
        _hideConfiguredDevice = 0;
        _hideUnavailable = false;
        try { _sdl.CloseDevice(); } catch { }
        _selectedDevice = 0;
        _selectedName = null;
        _deviceIsGamepad = true;
        _selectedIsXInput = false;
        RaiseStatus();
    }

    private void EnableInternal()
    {
        _requestedEnabled = true;
        ReconcileOutputState();
        RaiseStatus();
    }

    private void DisableInternal()
    {
        _requestedEnabled = false;
        StopVirtualOutput();
        RecoveryResult restore;
        try { restore = _hidHide.Restore(); }
        catch (Exception ex) { restore = new RecoveryResult(false, 1, ex.Message); }
        _hideActive = _hidHide.IsHiding;
        _hideUnavailable = false;
        _hideFailure = restore.Completed ? null : restore.Failure ?? "HidHide recovery remains pending.";
        _hideConfiguredDevice = 0;
        _virtualUserIndex = -1;
        RaiseStatus();
    }

    private void ReconcileOutputState()
    {
        if (!_requestedEnabled || !_sdl.HasOpenDevice)
        {
            StopVirtualOutput();
            RecoveryResult restore;
            try { restore = _hidHide.Restore(); }
            catch (Exception ex) { restore = new RecoveryResult(false, 1, ex.Message); }
            _hideActive = _hidHide.IsHiding;
            _hideUnavailable = false;
            _hideFailure = restore.Completed ? null : restore.Failure ?? "HidHide recovery remains pending.";
            _hideConfiguredDevice = 0;
            _virtualUserIndex = -1;
            return;
        }

        if (_virtual.IsConnected && _hideActive && _hideConfiguredDevice == _selectedDevice)
            return;

        StopVirtualOutput();

        // A prior virtual-driver connection failure should not mask the result of this fresh attempt.
        if (_driverMissing)
        {
            _driverMissing = false;
            _threadFailure = null;
        }

        var resolution = _sdl.ResolveHideTargets(_selectedIsXInput);
        HideApplyResult hideResult;
        try { hideResult = _hidHide.ConfigureHide(Environment.ProcessPath ?? string.Empty, resolution); }
        catch (Exception ex) { hideResult = new HideApplyResult(HideApplyStatus.Failed, ex.Message); }
        _hideActive = _hidHide.IsHiding;
        if (hideResult.Status != HideApplyStatus.Configured || !_hideActive)
        {
            RecoveryResult restore;
            try { restore = _hidHide.Restore(); }
            catch (Exception ex) { restore = new RecoveryResult(false, 1, ex.Message); }
            _hideActive = _hidHide.IsHiding;
            _hideUnavailable = true;
            _hideFailure = CombineFailure(
                hideResult.Failure ?? "HidHide did not confirm the requested device configuration.",
                restore.Completed ? null : restore.Failure ?? "HidHide recovery remains pending.");
            _hideConfiguredDevice = 0;
            _virtualUserIndex = -1;
            RaiseStatus(_hideFailure);
            return;
        }

        try
        {
            _virtual.Connect();
            StartRumbleEpoch();
            _driverMissing = false;
            _threadFailure = null;
            _hideUnavailable = false;
            _hideFailure = null;
            _hideConfiguredDevice = _selectedDevice;
            _virtualUserIndex = -1;
        }
        catch (Exception ex)
        {
            StopVirtualOutput();
            RecoveryResult restore;
            try { restore = _hidHide.Restore(); }
            catch (Exception cleanup) { restore = new RecoveryResult(false, 1, cleanup.Message); }
            _hideActive = _hidHide.IsHiding;
            _hideFailure = restore.Completed ? null : restore.Failure ?? "HidHide recovery remains pending.";
            _hideConfiguredDevice = 0;
            _driverMissing = true;
            _threadFailure = ex;
            RaiseStatus($"Virtual controller connection failed: {ex.Message}");
        }
    }

    private void ForwardPendingRumble()
    {
        if (!_rumbleMailbox.TryTake(out byte large, out byte small)) return;
        // 바이트(0..255) → SDL ushort(0..65535) 스케일(×257).
        ushort low = (ushort)(large * 257);
        ushort high = (ushort)(small * 257);
        _sdl.SendRumble(low, high);
    }

    // ---- 실시간 프리뷰 스냅샷(seqlock: 쓰기는 엔진 스레드, 읽기는 UI 스레드) ----

    private void PublishSnapshot(in XboxOutputState raw, in XboxOutputState processed)
    {
        // 홀수 버전 = 쓰기 중, 짝수 = 완료. 구조체가 워드보다 커서 tearing을 막는다.
        Volatile.Write(ref _snapVersion, _snapVersion + 1);
        _snapRaw = raw;
        _snapProcessed = processed;
        Volatile.Write(ref _snapVersion, _snapVersion + 1);
    }

    /// <summary>최신 raw/processed 상태를 읽는다(UI 프리뷰용). 발행 전이면 false.</summary>
    public bool TryGetSnapshot(out XboxOutputState raw, out XboxOutputState processed)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            long v1 = Volatile.Read(ref _snapVersion);
            if ((v1 & 1) != 0) continue; // 쓰기 중
            raw = _snapRaw;
            processed = _snapProcessed;
            long v2 = Volatile.Read(ref _snapVersion);
            if (v1 == v2 && v1 != 0)
                return true;
        }
        raw = default;
        processed = default;
        return false;
    }

    // ---- "눌러서 바인딩" 캡처 ----

    private const int CaptureAxisThreshold = 12000; // ~0.37 (32767 기준)

    private void TryCapture()
    {
        var cb = _captureCallback;
        var baseline = _captureBaseline;
        if (cb is null || baseline is null) return;
        var cur = _rawState;

        int nButtons = Math.Min(cur.Buttons.Length, baseline.Buttons.Length);
        for (int i = 0; i < nButtons; i++)
            if (cur.Buttons[i] && !baseline.Buttons[i])
            {
                FinishCapture(new CapturedInput(CaptureKind.Button, i, 0, default));
                return;
            }

        int nHats = Math.Min(cur.Hats.Length, baseline.Hats.Length);
        for (int i = 0; i < nHats; i++)
        {
            byte b = cur.Hats[i];
            if (b != 0 && b != baseline.Hats[i])
            {
                FinishCapture(new CapturedInput(CaptureKind.Hat, i, 0, FirstHatDirection(b)));
                return;
            }
        }

        int nAxes = Math.Min(cur.Axes.Length, baseline.Axes.Length);
        for (int i = 0; i < nAxes; i++)
        {
            int delta = cur.Axes[i] - baseline.Axes[i];
            if (Math.Abs(delta) > CaptureAxisThreshold)
            {
                FinishCapture(new CapturedInput(CaptureKind.Axis, i, delta > 0 ? 1 : -1, default));
                return;
            }
        }
    }

    private void FinishCapture(CapturedInput value)
    {
        var ticket = _captureTicket;
        var callback = _captureCallback;
        if (ticket is null || callback is null) return;
        _captureTicket = null;
        _captureCallback = null;
        _captureBaseline = null;
        try { callback(new CaptureCompletion(ticket.Value, value, CaptureEndReason.Captured)); }
        catch { /* UI callback failures must not terminate the input worker. */ }
    }

    private void CompleteCapture(CaptureEndReason reason)
    {
        var ticket = _captureTicket;
        var callback = _captureCallback;
        _captureTicket = null;
        _captureCallback = null;
        _captureBaseline = null;
        if (ticket is not null && callback is not null)
        {
            try { callback(new CaptureCompletion(ticket.Value, null, reason)); }
            catch { /* UI callback failures must not terminate the input worker. */ }
        }
    }

    private static HatDirection FirstHatDirection(byte b)
    {
        if ((b & (byte)HatDirection.Up) != 0) return HatDirection.Up;
        if ((b & (byte)HatDirection.Right) != 0) return HatDirection.Right;
        if ((b & (byte)HatDirection.Down) != 0) return HatDirection.Down;
        return HatDirection.Left;
    }

    private static RawJoystickState CopyRaw(RawJoystickState s)
    {
        var copy = new RawJoystickState(s.Axes.Length, s.Buttons.Length, s.Hats.Length);
        Array.Copy(s.Axes, copy.Axes, s.Axes.Length);
        Array.Copy(s.Buttons, copy.Buttons, s.Buttons.Length);
        Array.Copy(s.Hats, copy.Hats, s.Hats.Length);
        return copy;
    }

    private void RaiseStatus(string? message = null)
    {
        EngineState state;
        if (_driverMissing) state = EngineState.DriverMissing;
        else if (_threadFailure is not null) state = EngineState.Faulted;
        else if (!_requestedEnabled) state = EngineState.Disabled;
        else if (!_sdl.HasOpenDevice) state = EngineState.NoDevice;
        else if (_hideUnavailable) state = EngineState.HideUnavailable;
        else if (_virtual.IsConnected) state = EngineState.Active;
        else state = EngineState.Faulted;

        if (message is null && _hideFailure is not null) message = _hideFailure;

        var status = new EngineStatus(
            state,
            _selectedName,
            HidHideActive: _hideActive && _hidHide.IsHiding,
            message,
            VirtualUserIndex: _virtualUserIndex,
            RequestedEnabled: _requestedEnabled,
            InputAttached: _sdl.HasOpenDevice,
            OutputConnected: _virtual.IsConnected,
            Failure: _hideFailure ?? _threadFailure?.Message);
        lock (_statusSync) _status = status;
        try { StatusChanged?.Invoke(status); } catch { }
    }

    private static string CombineFailure(string primary, string? recovery)
        => string.IsNullOrWhiteSpace(recovery) ? primary : $"{primary} {recovery}";

    public void Dispose()
    {
        lock (_lifecycleSync)
            if (_disposed) return;

        var result = Stop(TimeSpan.FromSeconds(5));
        if (result.Status != EngineStopStatus.Completed)
            return; // Keep the signal and thread reference alive for a safe retry.

        lock (_lifecycleSync)
        {
            if (_disposed) return;
            _disposed = true;
            _wake.Dispose();
        }
    }
}
