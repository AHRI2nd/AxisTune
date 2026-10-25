using System.Collections.ObjectModel;
using Avalonia.Threading;
using AxisTune.App.Controls;
using AxisTune.App.Localization;
using AxisTune.App.Services;
using AxisTune.Core.Axis;
using AxisTune.Core.Controls;
using AxisTune.Core.Profiles;
using AxisTune.Input.Sdl;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AxisTune.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private static readonly (AxisChannel Channel, string LabelKey)[] ChannelDefs =
    {
        (AxisChannel.LeftStickX, "Ch_LSX"),
        (AxisChannel.LeftStickY, "Ch_LSY"),
        (AxisChannel.RightStickX, "Ch_RSX"),
        (AxisChannel.RightStickY, "Ch_RSY"),
        (AxisChannel.LeftTrigger, "Ch_LT"),
        (AxisChannel.RightTrigger, "Ch_RT"),
    };

    private readonly TuningEngine _engine;
    private readonly AppSettings _settings;
    private readonly ProfileDocumentDto _document;
    private NamedProfileDto _activeProfile;

    private readonly DispatcherTimer _previewTimer;
    private readonly DispatcherTimer _saveTimer;

    private bool _suppressToggle;
    private bool _loadingProfile;
    private EngineStatus _lastStatus;
    private bool _canSaveProfileDocument = true;
    private bool _canSaveSettings = true;
    private DocumentLoadStatus _settingsLoadStatus;
    private bool _showProfileLoadWarning;
    private readonly MappingCaptureSession _mappingCapture = new();
    private MappingViewModel? _captureOwner;

    public ObservableCollection<DeviceItemViewModel> Devices { get; } = new();
    public ObservableCollection<ProfileListItemViewModel> Profiles { get; } = new();
    public ObservableCollection<AxisTuningViewModel> Channels { get; } = new();

    // 게임패드 다이어그램: 선택된 컨트롤 + 라이브 상태.
    [ObservableProperty] private ControllerControl selectedControl;
    [ObservableProperty] private XboxOutputState liveState;

    /// <summary>다이어그램 클릭으로 강조된 항목을 화면에 스크롤하도록 코드비하인드에 요청.</summary>
    public event Action<object>? ScrollToRequested;

    public DriverStatusViewModel ViGEmDriver { get; }
    public DriverStatusViewModel HidHideDriver { get; }

    [ObservableProperty] private DeviceItemViewModel? selectedDevice;
    [ObservableProperty] private ProfileListItemViewModel? selectedProfile;
    [ObservableProperty] private MappingViewModel mapping = null!;
    [ObservableProperty] private string activeProfileName = string.Empty;
    [ObservableProperty] private bool manualMappingEnabled;
    [ObservableProperty] private int selectedTabIndex;
    [ObservableProperty] private bool isDriverEnabled;
    [ObservableProperty] private int languageIndex;
    [ObservableProperty] private string statusText = string.Empty;
    [ObservableProperty] private string statusDetail = string.Empty;
    [ObservableProperty] private string documentWarningText = string.Empty;
    [ObservableProperty] private string statusColor = "#9AA0A6";
    [ObservableProperty] private string virtualSlotText = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AnyDriverMissing))]
    private bool viGEmAvailable = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AnyDriverMissing))]
    private bool hidHideAvailable = true;

    public bool AnyDriverMissing => !ViGEmAvailable || !HidHideAvailable;
    [ObservableProperty] private bool runAtStartup;
    [ObservableProperty] private bool minimizeToTrayOnClose = true;
    [ObservableProperty] private bool autoEnableOnStartup;
    [ObservableProperty] private bool checkForUpdatesOnStartup = true;
    [ObservableProperty] private bool updateAvailable;
    [ObservableProperty] private string updateText = string.Empty;
    [ObservableProperty] private string updateStatusText = string.Empty;

    public string CurrentVersionText => Localizer.Instance.Format("Update_Current", UpdateChecker.CurrentVersion);

    private string _latestReleaseUrl = UpdateChecker.ReleasesPage;
    private UpdateInfo? _lastUpdate;

    public MainViewModel(
        TuningEngine engine,
        AppSettings settings,
        DocumentLoadStatus settingsLoadStatus = DocumentLoadStatus.Loaded,
        bool canSaveSettings = true)
    {
        _engine = engine;
        _settings = settings;
        _settingsLoadStatus = settingsLoadStatus;
        _canSaveSettings = canSaveSettings;

        ViGEmDriver = new DriverStatusViewModel(
            DriverKind.ViGEmBus, "ViGEmBus", "Drv_ViGEm_Desc",
            DriverStatus.IsViGEmAvailable);
        HidHideDriver = new DriverStatusViewModel(
            DriverKind.HidHide, "HidHide", "Drv_HidHide_Desc",
            () => _engine.IsHidHideInstalled);

        var profileLoad = ProfileDocumentStore.Load();
        _document = profileLoad.Value;
        _canSaveProfileDocument = profileLoad.CanSave;
        _showProfileLoadWarning = profileLoad.Status is DocumentLoadStatus.RecoveredDefault or DocumentLoadStatus.AccessFailed or DocumentLoadStatus.UnsupportedVersion;
        _activeProfile = ResolveActiveProfile();

        foreach (var p in _document.Profiles)
            Profiles.Add(new ProfileListItemViewModel(p.Id, p.Name));

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _previewTimer.Tick += OnPreviewTick;
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveTimer.Tick += OnSaveTick;

        LoadActiveProfile();

        _suppressToggle = true;
        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == _activeProfile.Id);
        LanguageIndex = settings.Language == AppLanguage.English ? 1 : 0;
        RunAtStartup = StartupManager.IsEnabled();
        MinimizeToTrayOnClose = settings.MinimizeToTrayOnClose;
        AutoEnableOnStartup = settings.AutoEnableOnStartup;
        CheckForUpdatesOnStartup = settings.CheckForUpdatesOnStartup;
        StatusText = Localizer.Instance.Get("Status_Ready");
        RefreshDocumentWarning();
        _suppressToggle = false;

        _engine.StatusChanged += OnEngineStatusChanged;
        _engine.DeviceListChanged += OnDeviceListChanged;
        Localizer.Instance.LanguageChanged += OnLanguageChanged;

        SelectedTabIndex = settings.LastTab; // 마지막 탭 복원(게임패드 라이브 프리뷰 재개 포함)
    }

    partial void OnLanguageIndexChanged(int value)
    {
        if (_suppressToggle) return;
        var lang = value == 1 ? AppLanguage.English : AppLanguage.Korean;
        Localizer.Instance.SetLanguage(lang);
        _settings.Language = lang;
        SaveSettings();
    }

    private void OnLanguageChanged()
    {
        // 코드에서 만든 동적 문자열을 다시 현지화.
        ApplyStatus(_lastStatus);
        foreach (var ch in Channels) ch.RefreshLocalized();
        foreach (var d in Devices) d.RefreshLocalized();
        Mapping?.RefreshLocalized();
        ViGEmDriver.RefreshLocalized();
        HidHideDriver.RefreshLocalized();
        OnPropertyChanged(nameof(CurrentVersionText));
        ApplyUpdateInfo(_lastUpdate, manual: false); // 업데이트 배너 문구 재현지화
        RefreshDocumentWarning();
    }

    private NamedProfileDto ResolveActiveProfile()
    {
        var match = _document.Profiles.FirstOrDefault(p => p.Id == _document.ActiveProfileId);
        return match ?? _document.Profiles[0];
    }

    // ---- 프로파일 로드/전환 ----

    private void LoadActiveProfile()
    {
        InvalidateMappingCapture();
        _loadingProfile = true;

        EnsureAxisCount(_activeProfile);
        _engine.Profile = ProfileSerializer.ToProfile(_activeProfile.Axes);
        _engine.RequestSetMapping(_activeProfile.Mapping is null
            ? null
            : ProfileSerializer.ToControllerMapping(_activeProfile.Mapping));

        ActiveProfileName = _activeProfile.Name;
        ManualMappingEnabled = _activeProfile.Mapping is not null;

        BuildChannels();

        if (Mapping is not null)
        {
            Mapping.Changed -= OnMappingChanged;
            Mapping.CaptureRequested -= OnMappingCaptureRequested;
            Mapping.CaptureCancellationRequested -= OnMappingCaptureCancellationRequested;
        }
        Mapping = new MappingViewModel(_activeProfile.Mapping);
        Mapping.Changed += OnMappingChanged;
        Mapping.CaptureRequested += OnMappingCaptureRequested;
        Mapping.CaptureCancellationRequested += OnMappingCaptureCancellationRequested;

        _loadingProfile = false;
    }

    private static void EnsureAxisCount(NamedProfileDto profile)
    {
        var axes = profile.Axes.Axes;
        while (axes.Count < AxisChannelInfo.Count)
        {
            axes.Add(new AxisConfigDto
            {
                Kind = ProfileSerializer.DefaultKind(axes.Count),
                Curve = ProfileSerializer.FromCurveDefinition(Core.Curves.CurveDefinition.Linear()),
            });
        }
    }

    private void BuildChannels()
    {
        Channels.Clear();
        for (int i = 0; i < ChannelDefs.Length; i++)
        {
            var def = ChannelDefs[i];
            var vm = new AxisTuningViewModel(def.Channel, def.LabelKey, _activeProfile.Axes.Axes[i]);
            // 모든 채널이 동시에 표시/편집 가능하므로 클로저로 어떤 인스턴스인지 식별.
            vm.Changed += () => OnChannelChanged(vm);
            Channels.Add(vm);
        }
    }

    partial void OnSelectedProfileChanged(ProfileListItemViewModel? value)
    {
        if (_suppressToggle || value is null) return;
        var profile = _document.Profiles.FirstOrDefault(p => p.Id == value.Id);
        if (profile is null) return;

        _activeProfile = profile;
        _document.ActiveProfileId = profile.Id;
        LoadActiveProfile();
        SaveSoon();
    }

    [RelayCommand]
    private void AddProfile()
    {
        if (_document.Profiles.Count >= ProfileValidator.MaximumProfiles)
        {
            DocumentWarningText = Localizer.Instance.Get("Data_ProfileLimit");
            return;
        }
        var profile = ProfileSerializer.CreateDefaultProfile(
            Localizer.Instance.Format("Profile_NewName", _document.Profiles.Count + 1));
        _document.Profiles.Add(profile);
        var item = new ProfileListItemViewModel(profile.Id, profile.Name);
        Profiles.Add(item);
        SelectedProfile = item; // 전환
        SaveSoon();
    }

    [RelayCommand]
    private void DeleteProfile()
    {
        if (_document.Profiles.Count <= 1) return; // 최소 1개 유지
        var current = _document.Profiles.FirstOrDefault(p => p.Id == _activeProfile.Id);
        if (current is null) return;

        _document.Profiles.Remove(current);
        var item = Profiles.FirstOrDefault(p => p.Id == current.Id);
        if (item is not null) Profiles.Remove(item);

        SelectedProfile = Profiles.FirstOrDefault();
        SaveSoon();
    }

    partial void OnActiveProfileNameChanged(string value)
    {
        if (_loadingProfile) return;
        _activeProfile.Name = value;
        var item = Profiles.FirstOrDefault(p => p.Id == _activeProfile.Id);
        if (item is not null) item.Name = value;
        SaveSoon();
    }

    partial void OnManualMappingEnabledChanged(bool value)
    {
        if (_loadingProfile) return;

        if (!value)
            InvalidateMappingCapture();

        if (value)
        {
            // 현재 매핑(비어 있을 수 있음)을 활성화 → 엔진이 조이스틱 모드로 전환.
            _activeProfile.Mapping = Mapping.ToDto();
            _engine.RequestSetMapping(Mapping.ToMapping());
        }
        else
        {
            _activeProfile.Mapping = null;
            _engine.RequestSetMapping(null);
        }
        SaveSoon();
    }

    private void OnMappingChanged()
    {
        if (_loadingProfile) return;
        if (ManualMappingEnabled)
        {
            _activeProfile.Mapping = Mapping.ToDto();
            _engine.RequestSetMapping(Mapping.ToMapping());
        }
        SaveSoon();
    }

    private void OnMappingCaptureRequested(MappingViewModel owner, BindingRowViewModel row)
    {
        InvalidateMappingCapture();
        if (!ReferenceEquals(owner, Mapping)) return;

        var ticket = _mappingCapture.Begin(owner, row);
        _captureOwner = owner;
        owner.BeginCapture(ticket, row);
        _engine.RequestCaptureInput(ticket, completion =>
            Dispatcher.UIThread.Post(() => OnMappingCaptureCompleted(owner, row, completion)));
    }

    private void OnMappingCaptureCancellationRequested(MappingViewModel owner)
    {
        if (ReferenceEquals(owner, Mapping))
            InvalidateMappingCapture();
    }

    private void OnMappingCaptureCompleted(
        MappingViewModel owner,
        BindingRowViewModel row,
        CaptureCompletion completion)
    {
        if (!_mappingCapture.TryComplete(completion.Ticket, owner, row, Mapping)) return;
        _captureOwner = null;
        owner.CompleteCapture(completion);
    }

    private void InvalidateMappingCapture()
    {
        var ticket = _mappingCapture.Invalidate();
        if (ticket is null) return;
        _captureOwner?.CancelCapture(ticket.Value);
        _captureOwner = null;
        _engine.RequestCancelCapture(ticket.Value);
    }

    private void OnChannelChanged(AxisTuningViewModel channel)
    {
        if (_loadingProfile) return;
        int index = (int)channel.Channel;
        var dto = channel.ToDto();
        _activeProfile.Axes.Axes[index] = dto;

        var config = ProfileSerializer.ToAxisConfig(dto);
        _engine.Profile = _engine.Profile.WithAxis(channel.Channel, config);
        SaveSoon();
    }

    // ---- 저장(디바운스) ----

    private void SaveSoon()
    {
        if (!_canSaveProfileDocument) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void OnSaveTick(object? sender, EventArgs e)
    {
        _saveTimer.Stop();
        if (_canSaveProfileDocument)
            _ = PersistProfileAsync();
    }

    private void SaveSettings()
    {
        if (_canSaveSettings)
            _ = PersistSettingsAsync();
    }

    public void SaveSettingsNow() => SaveSettings();

    public async Task<SaveResult> FlushPendingAsync(CancellationToken cancellationToken = default)
    {
        var tasks = new List<Task<SaveResult>>(2);
        if (_canSaveProfileDocument) tasks.Add(ProfileDocumentStore.FlushPendingAsync(_document, cancellationToken));
        if (_canSaveSettings) tasks.Add(SettingsStore.FlushPendingAsync(_settings, cancellationToken));
        if (tasks.Count == 0) return new(true);

        var results = await Task.WhenAll(tasks).ConfigureAwait(true);
        var failure = results.FirstOrDefault(result => !result.Success);
        return failure ?? new SaveResult(true);
    }

    public void NotifyPersistenceFailure() => DocumentWarningText = Localizer.Instance.Get("Data_SaveFailed");

    private async Task PersistProfileAsync()
    {
        var result = await ProfileDocumentStore.SaveAsync(_document).ConfigureAwait(true);
        if (!result.Success) NotifyPersistenceFailure();
    }

    private async Task PersistSettingsAsync()
    {
        var result = await SettingsStore.SaveAsync(_settings).ConfigureAwait(true);
        if (!result.Success) NotifyPersistenceFailure();
    }

    private void RefreshDocumentWarning()
    {
        string? key = _showProfileLoadWarning
            ? (_canSaveProfileDocument ? "Data_ProfileRecovered" : "Data_ProfileReadOnly")
            : _settingsLoadStatus switch
            {
                DocumentLoadStatus.RecoveredDefault => _canSaveSettings ? "Data_SettingsRecovered" : "Data_SettingsReadOnly",
                DocumentLoadStatus.AccessFailed or DocumentLoadStatus.UnsupportedVersion => "Data_SettingsReadOnly",
                _ => null,
            };
        DocumentWarningText = key is null ? string.Empty : Localizer.Instance.Get(key);
    }

    // ---- 장치 ----

    public void ProbeDrivers()
    {
        ViGEmDriver.Refresh();
        HidHideDriver.Refresh();
        ViGEmAvailable = ViGEmDriver.IsInstalled;
        HidHideAvailable = HidHideDriver.IsInstalled;
    }

    [RelayCommand]
    private void GoToDrivers() => SelectedTabIndex = 3;

    // ---- 업데이트 확인 ----

    /// <summary>앱 시작 시 호출 — 설정이 켜져 있으면 백그라운드로 업데이트 확인.</summary>
    public void RunStartupUpdateCheck()
    {
        if (CheckForUpdatesOnStartup)
            _ = CheckUpdatesAsync(manual: false);
    }

    [RelayCommand]
    private Task CheckUpdatesNow() => CheckUpdatesAsync(manual: true);

    private async Task CheckUpdatesAsync(bool manual)
    {
        if (manual) UpdateStatusText = Localizer.Instance.Get("Update_Checking");
        var info = await UpdateChecker.CheckAsync();
        Dispatcher.UIThread.Post(() => ApplyUpdateInfo(info, manual));
    }

    private void ApplyUpdateInfo(UpdateInfo? info, bool manual)
    {
        _lastUpdate = info;
        if (info is { IsNewer: true })
        {
            _latestReleaseUrl = info.ReleaseUrl;
            UpdateText = Localizer.Instance.Format("Update_Available", "v" + info.LatestVersion, info.CurrentVersion);
            UpdateAvailable = true;
            UpdateStatusText = string.Empty;
        }
        else
        {
            UpdateAvailable = false;
            UpdateStatusText = manual
                ? (info is null ? string.Empty : Localizer.Instance.Get("Update_UpToDate"))
                : string.Empty;
        }
    }

    [RelayCommand]
    private void OpenUpdate() => DriverInstaller.OpenUrl(_latestReleaseUrl);

    [RelayCommand]
    private void DismissUpdate() => UpdateAvailable = false;

    partial void OnCheckForUpdatesOnStartupChanged(bool value)
    {
        if (_suppressToggle) return;
        _settings.CheckForUpdatesOnStartup = value;
        SaveSettings();
    }

    [RelayCommand]
    public void RefreshDevices()
    {
        _engine.RequestEnumerate(list =>
            Dispatcher.UIThread.Post(() => PopulateDevices(list, isHotPlug: false)));
    }

    private void OnDeviceListChanged(IReadOnlyList<DetectedGamepad> list, bool selectedDeviceRemoved)
        => Dispatcher.UIThread.Post(() => PopulateDevices(list, isHotPlug: true, selectedDeviceRemoved));

    private void PopulateDevices(IReadOnlyList<DetectedGamepad> list, bool isHotPlug, bool selectedDeviceRemoved = false)
    {
        uint? keepId = selectedDeviceRemoved ? null : SelectedDevice?.InstanceId;
        string? keepPath = selectedDeviceRemoved
            ? _settings.LastDevicePath
            : SelectedDevice?.DevicePath ?? _settings.LastDevicePath;

        Devices.Clear();
        DeviceItemViewModel? toSelect = null;
        foreach (var d in list)
        {
            var item = new DeviceItemViewModel(d);
            Devices.Add(item);
            if (!selectedDeviceRemoved && keepId.HasValue && d.InstanceId == keepId.Value)
                toSelect = item;
        }

        if (toSelect is null && !string.IsNullOrWhiteSpace(keepPath))
        {
            var pathMatch = DeviceSelectionPolicy.FindUniquePathMatch(list, keepPath);
            if (pathMatch is not null)
                toSelect = Devices.FirstOrDefault(item => item.InstanceId == pathMatch.InstanceId);
        }

        if (toSelect is null && !isHotPlug && Devices.Count > 0)
            toSelect = Devices[0];

        SelectedDevice = toSelect;
    }

    partial void OnSelectedDeviceChanged(DeviceItemViewModel? value)
    {
        InvalidateMappingCapture();
        if (value is null) return;

        // 미인식 장치는 수동 매핑이 필요 → 자동으로 켠다.
        if (!value.IsGamepad && !ManualMappingEnabled)
            ManualMappingEnabled = true;

        _engine.RequestSelectDevice(value.InstanceId, value.Name, value.IsGamepad, _ => { },
            isLikelyXInput: value.Kind == GamepadKind.Xbox);
        _settings.LastDeviceInstanceId = value.InstanceId;
        _settings.LastDeviceName = value.Name;
        _settings.LastDevicePath = value.DevicePath;
        SaveSettings();
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        _settings.LastTab = value;
        SaveSettings();

        // 튜닝(1)·매핑(2) 탭에서 게임패드 라이브 프리뷰를 켠다.
        bool diagram = value is 1 or 2;
        _engine.PreviewEnabled = diagram;
        if (diagram)
        {
            _previewTimer.Start();
            RebuildSelection(); // 탭 모드(튜닝/매핑)에 맞게 패널 재구성
        }
        else
        {
            _previewTimer.Stop();
            foreach (var ch in Channels) ch.PreviewInput = -1;
        }
    }

    private void OnPreviewTick(object? sender, EventArgs e)
    {
        if (!_engine.TryGetSnapshot(out var raw, out var processed)) return;

        LiveState = processed; // 게임패드 다이어그램 라이브 상태

        // 모든 채널이 항상 표시되므로 전부 갱신(6개 GetAxis 호출, UI 타이머 경로라 부담 없음).
        foreach (var channel in Channels)
        {
            float inVal = raw.GetAxis(channel.Channel);
            float outVal = processed.GetAxis(channel.Channel);
            channel.PreviewInput = channel.IsStick ? Math.Abs(inVal) : Math.Max(0f, inVal);
            channel.PreviewOutput = channel.IsStick ? Math.Abs(outVal) : Math.Max(0f, outVal);
        }
    }

    // ---- 게임패드 다이어그램 선택 → 강조 + 스크롤 ----

    partial void OnSelectedControlChanged(ControllerControl value) => RebuildSelection();

    /// <summary>
    /// 선택된 컨트롤에 대응하는 채널/바인딩 행을 강조(IsHighlighted)하고, 현재 탭의
    /// 리스트에서 그 항목으로 스크롤하도록 코드비하인드에 요청한다.
    /// </summary>
    private void RebuildSelection()
    {
        foreach (var ch in Channels) ch.IsHighlighted = false;
        foreach (var r in Mapping.ButtonRows) r.IsHighlighted = false;
        foreach (var r in Mapping.AxisRows) r.IsHighlighted = false;

        var c = SelectedControl;
        if (c == ControllerControl.None) return;

        object? scrollTarget = null;
        bool onMappingTab = SelectedTabIndex == 2;

        if (c.IsStick())
        {
            var (xCh, yCh) = c == ControllerControl.LeftStick
                ? (AxisChannel.LeftStickX, AxisChannel.LeftStickY)
                : (AxisChannel.RightStickX, AxisChannel.RightStickY);

            var xVm = Channels.FirstOrDefault(ch => ch.Channel == xCh);
            var yVm = Channels.FirstOrDefault(ch => ch.Channel == yCh);
            if (xVm is not null) xVm.IsHighlighted = true;
            if (yVm is not null) yVm.IsHighlighted = true;

            var xRow = Mapping.AxisRows.FirstOrDefault(r => r.Axis == xCh);
            var yRow = Mapping.AxisRows.FirstOrDefault(r => r.Axis == yCh);
            if (xRow is not null) xRow.IsHighlighted = true;
            if (yRow is not null) yRow.IsHighlighted = true;
            var thumbRow = Mapping.ButtonRows.FirstOrDefault(r => r.Button == c.ToButton());
            if (thumbRow is not null) thumbRow.IsHighlighted = true;

            scrollTarget = onMappingTab ? (object?)xRow ?? thumbRow : xVm;
        }
        else if (c.IsTrigger())
        {
            var ch = c == ControllerControl.LeftTrigger ? AxisChannel.LeftTrigger : AxisChannel.RightTrigger;
            var vm = Channels.FirstOrDefault(x => x.Channel == ch);
            if (vm is not null) vm.IsHighlighted = true;
            var row = Mapping.AxisRows.FirstOrDefault(r => r.Axis == ch);
            if (row is not null) row.IsHighlighted = true;

            scrollTarget = onMappingTab ? (object?)row : vm;
        }
        else
        {
            // 버튼은 튜닝 대상이 아니므로 매핑 탭에서만 강조/스크롤.
            var row = Mapping.ButtonRows.FirstOrDefault(r => r.Button == c.ToButton());
            if (row is not null) row.IsHighlighted = true;
            scrollTarget = onMappingTab ? row : null;
        }

        if (scrollTarget is not null)
            ScrollToRequested?.Invoke(scrollTarget);
    }

    partial void OnIsDriverEnabledChanged(bool value)
    {
        if (_suppressToggle) return;
        _engine.RequestSetEnabled(value);
    }

    partial void OnRunAtStartupChanged(bool value)
    {
        if (_suppressToggle) return;
        StartupManager.SetEnabled(value);
        _settings.RunAtStartup = value;
        SaveSettings();
    }

    partial void OnMinimizeToTrayOnCloseChanged(bool value)
    {
        if (_suppressToggle) return;
        _settings.MinimizeToTrayOnClose = value;
        SaveSettings();
    }

    partial void OnAutoEnableOnStartupChanged(bool value)
    {
        if (_suppressToggle) return;
        _settings.AutoEnableOnStartup = value;
        SaveSettings();
    }

    private void OnEngineStatusChanged(EngineStatus status)
        => Dispatcher.UIThread.Post(() => ApplyStatus(status));

    private void ApplyStatus(EngineStatus status)
    {
        _lastStatus = status;
        var loc = Localizer.Instance;

        _suppressToggle = true;
        IsDriverEnabled = status.RequestedEnabled;
        _suppressToggle = false;

        (string textKey, string color) = status.State switch
        {
            EngineState.Active => ("Status_Active", "#34C759"),
            EngineState.NoDevice => ("Status_NoDevice", "#FF9F0A"),
            EngineState.DriverMissing => ("Status_DriverMissing", "#FF3B30"),
            EngineState.Faulted => ("Status_EngineFailure", "#FF3B30"),
            EngineState.HideUnavailable => ("Status_HideUnavailable", "#FF3B30"),
            _ => ("Status_Disabled", "#9AA0A6"),
        };
        StatusText = loc.Get(textKey);
        StatusColor = color;

        // 메시지는 키일 수도(현지화), 리터럴일 수도(예외 텍스트) 있다. Get은 미존재 키를 그대로 반환.
        StatusDetail = status.Message is not null
            ? loc.Get(status.Message)
            : (status.HidHideActive ? loc.Get("Detail_HidHideActive") : string.Empty);

        VirtualSlotText = status.State == EngineState.Active
            ? (status.VirtualUserIndex >= 0
                ? loc.Format("Slot_Known", status.VirtualUserIndex + 1)
                : loc.Get("Slot_Pending"))
            : string.Empty;
    }
}
