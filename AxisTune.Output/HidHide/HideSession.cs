using System.Diagnostics;
using System.Security.Principal;

namespace AxisTune.Output.HidHide;

public sealed record InstallationIdentity(string InstallationId, string CanonicalInstallRoot)
{
    public static InstallationIdentity Current()
    {
        string executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("The current executable path is unavailable.");
        string root = Path.GetFullPath(Path.GetDirectoryName(executable)!);
        return new InstallationIdentity("AxisTune", root);
    }
}

public sealed record SessionIdentity(string UserSid, int SessionId, int Pid, long StartTimeUtcTicks)
{
    public static SessionIdentity Current()
    {
        using var process = Process.GetCurrentProcess();
        string sid = WindowsIdentity.GetCurrent().User?.Value
            ?? throw new InvalidOperationException("The current user SID is unavailable.");
        return new SessionIdentity(sid, process.SessionId, process.Id, process.StartTime.ToUniversalTime().Ticks);
    }
}

/// <summary>Durable intent and ownership for one AxisTune process.</summary>
public sealed record HideRecoveryRecord(
    InstallationIdentity Install,
    SessionIdentity Session,
    bool OriginalIsActive,
    bool ActiveEnabledByAxisTune,
    string[] BaselineBlockedIds,
    string[] BaselineApplicationPaths,
    string[] RequestedBlockedIds,
    string[] RequestedApplicationPaths,
    string[] OwnedBlockedIds,
    string[] OwnedApplicationPaths,
    bool PendingActiveRestore = false);

public interface IHideRecoveryStore
{
    HideRecoveryRecord? Load();
    IReadOnlyList<HideRecoveryRecord> LoadAll();
    void Save(HideRecoveryRecord record);
    void Clear();
    void Clear(SessionIdentity session);
    IDisposable AcquireLock();
}

public interface IHideDeviceBackend
{
    bool IsInstalled { get; }
    bool IsOperational { get; }
    bool IsActive { get; set; }
    IReadOnlyList<string> BlockedInstanceIds { get; }
    IReadOnlyList<string> ApplicationPaths { get; }
    void AddBlockedInstanceId(string instanceId);
    void RemoveBlockedInstanceId(string instanceId);
    void AddApplicationPath(string path);
    void RemoveApplicationPath(string path);
}

public sealed record RecoveryResult(bool Completed, int PendingEntries = 0, string? Failure = null)
{
    public static RecoveryResult Success { get; } = new(true);
}

public enum HideApplyStatus
{
    Unsupported,
    Failed,
    Configured,
}

/// <summary>Configured confirms HidHide list/active read-back, not that every game API is blocked.</summary>
public sealed record HideApplyResult(HideApplyStatus Status, string? Failure = null);
