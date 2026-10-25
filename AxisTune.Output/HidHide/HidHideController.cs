using Nefarius.Drivers.HidHide;

namespace AxisTune.Output.HidHide;

/// <summary>
/// HidHide 제어 래퍼. 물리 장치를 게임으로부터 숨기고, 우리 앱 프로세스를
/// 화이트리스트에 등록해 SDL이 해당 장치를 계속 읽을 수 있게 한다.
/// </summary>
public sealed class HidHideController
{
    private readonly IHideDeviceBackend _backend;
    private readonly IHideRecoveryStore _store;
    private readonly RecoveryCoordinator _recovery;

    public HidHideController()
    {
        var service = new HidHideControlService();
        _backend = new HidHideServiceBackend(service);
        var install = InstallationIdentity.Current();
        var session = SessionIdentity.Current();
        _store = new FileHideRecoveryStore(install, session);
        _recovery = new RecoveryCoordinator(_store, _backend, install, session);
        try { RecoveryStatus = _recovery.Recover(install, session: null); }
        catch (Exception ex) { RecoveryStatus = new RecoveryResult(false, 1, ex.Message); }
    }

    public HidHideController(IHideDeviceBackend backend, IHideRecoveryStore store, InstallationIdentity install, SessionIdentity session)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _recovery = new RecoveryCoordinator(store, backend, install, session);
        RecoveryStatus = RecoveryResult.Success;
    }

    public RecoveryResult RecoveryStatus { get; }

    /// <summary>HidHide 드라이버 설치 여부.</summary>
    public bool IsInstalled
    {
        get { try { return _backend.IsInstalled; } catch { return false; } }
    }

    /// <summary>드라이버가 정상 동작 가능한 상태인지.</summary>
    public bool IsOperational
    {
        get { try { return _backend.IsOperational; } catch { return false; } }
    }

    /// <summary>이 세션에서 실제로 숨긴 장치가 있는지(=원본이 다른 앱에 숨겨졌는지).</summary>
    public bool IsHiding
    {
        get
        {
            try
            {
                var record = _store.Load();
                return record is not null && (record.RequestedBlockedIds.Length > 0 || record.OwnedBlockedIds.Length > 0);
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// 앱 실행 파일을 화이트리스트에 등록(중복 방지). 등록된 앱은 숨겨진 장치를
    /// 계속 볼 수 있으므로 SDL 입력 읽기가 유지된다.
    /// </summary>
    public void EnsureWhitelisted(string applicationPath)
    {
        _recovery.EnsureWhitelisted(applicationPath);
    }

    /// <summary>지정한 instance id들을 숨기고 숨김 기능을 활성화한다.</summary>
    public void HideInstances(IReadOnlyList<string> instanceIds)
    {
        _recovery.HideInstances(instanceIds);
    }

    /// <summary>이 세션에서 숨긴 장치를 복원하고 숨김 기능을 비활성화한다.</summary>
    public void Restore()
    {
        _recovery.Restore();
    }
}

internal sealed class HidHideServiceBackend(HidHideControlService service) : IHideDeviceBackend
{
    public bool IsInstalled => service.IsInstalled;
    public bool IsOperational => service.IsOperational;
    public bool IsActive { get => service.IsActive; set => service.IsActive = value; }
    public IReadOnlyList<string> BlockedInstanceIds => service.BlockedInstanceIds.ToArray();
    public IReadOnlyList<string> ApplicationPaths => service.ApplicationPaths.ToArray();
    public void AddBlockedInstanceId(string instanceId) => service.AddBlockedInstanceId(instanceId);
    public void RemoveBlockedInstanceId(string instanceId) => service.RemoveBlockedInstanceId(instanceId);
    public void AddApplicationPath(string path) => service.AddApplicationPath(path, throwIfInvalid: false);
    public void RemoveApplicationPath(string path) => service.RemoveApplicationPath(path);
}
