namespace AxisTune.Output.HidHide;

/// <summary>
/// Serializes AxisTune HidHide changes and retires only entries this installation recorded as owned.
/// HidHide has no external-client ownership API, so uncertain global activation changes are retained.
/// </summary>
public sealed class RecoveryCoordinator
{
    private readonly IHideRecoveryStore _store;
    private readonly IHideDeviceBackend _backend;
    private readonly InstallationIdentity _install;
    private readonly SessionIdentity _session;
    private readonly Func<SessionIdentity, bool> _isSessionAlive;

    public RecoveryCoordinator(
        IHideRecoveryStore store,
        IHideDeviceBackend backend,
        InstallationIdentity install,
        SessionIdentity session,
        Func<SessionIdentity, bool>? isSessionAlive = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _install = install ?? throw new ArgumentNullException(nameof(install));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _isSessionAlive = isSessionAlive ?? IsSessionAlive;
    }

    public RecoveryResult EnsureWhitelisted(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return new RecoveryResult(false, 1, "Executable path is empty.");

        using var gate = _store.AcquireLock();
        {
            var record = GetOrCreateRecord();
            string[] requested = AddDistinct(record.RequestedApplicationPaths, executablePath);
            bool alreadyPresent = Contains(_backend.ApplicationPaths, executablePath);
            string[] owned = alreadyPresent ? record.OwnedApplicationPaths : AddDistinct(record.OwnedApplicationPaths, executablePath);
            record = record with { RequestedApplicationPaths = requested, OwnedApplicationPaths = owned };
            _store.Save(record); // Persist intent before changing the driver list.
            if (!alreadyPresent)
                _backend.AddApplicationPath(executablePath);
            return RecoveryResult.Success;
        }
    }

    public RecoveryResult HideInstances(IReadOnlyList<string> instanceIds)
    {
        ArgumentNullException.ThrowIfNull(instanceIds);
        using var gate = _store.AcquireLock();
            var record = GetOrCreateRecord();
            string[] targets = instanceIds.Where(static id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (string id in targets)
            {
                bool present = Contains(_backend.BlockedInstanceIds, id);
                record = record with
                {
                    RequestedBlockedIds = AddDistinct(record.RequestedBlockedIds, id),
                    OwnedBlockedIds = present ? record.OwnedBlockedIds : AddDistinct(record.OwnedBlockedIds, id),
                };
                _store.Save(record); // Journal the device before AddBlockedInstanceId.
                if (!present)
                    _backend.AddBlockedInstanceId(id);
            }

            if (targets.Length > 0 && !_backend.IsActive)
            {
                record = record with { ActiveEnabledByAxisTune = !record.OriginalIsActive };
                _store.Save(record);
                _backend.IsActive = true;
            }
            return RecoveryResult.Success;
    }

    public RecoveryResult Restore()
    {
        using var gate = _store.AcquireLock();
        var record = _store.Load();
        return record is null ? RecoveryResult.Success : RestoreLocked(record);
    }

    /// <summary>Recover one named session, or all records whose process identity is no longer alive.</summary>
    public RecoveryResult Recover(InstallationIdentity install, SessionIdentity? session)
    {
        if (!SameInstall(_install, install))
            return new RecoveryResult(false, 1, "Installation identity does not match the recovery store.");

        using var gate = _store.AcquireLock();
        var records = _store.LoadAll().Where(r => SameInstall(r.Install, install)).ToArray();
        var targets = session is null
            ? records.Where(r => !_isSessionAlive(r.Session)).ToArray()
            : records.Where(r => SameSession(r.Session, session)).ToArray();
        int recovered = 0;
        int pending = 0;
        string? failure = null;
        foreach (var record in targets)
        {
            var result = RestoreLocked(record);
            if (result.Completed) recovered++;
            else { pending += Math.Max(1, result.PendingEntries); failure ??= result.Failure; }
        }
        return new RecoveryResult(pending == 0, pending, failure ?? (pending == 0 ? null : "One or more recovery records remain."));
    }

    private HideRecoveryRecord GetOrCreateRecord()
    {
        var current = _store.Load();
        if (current is not null)
            return current;

        var shared = _store.LoadAll().FirstOrDefault(r => SameInstall(r.Install, _install));
        return new HideRecoveryRecord(
            _install,
            _session,
            shared?.OriginalIsActive ?? _backend.IsActive,
            shared?.ActiveEnabledByAxisTune ?? false,
            shared?.BaselineBlockedIds.ToArray() ?? _backend.BlockedInstanceIds.ToArray(),
            shared?.BaselineApplicationPaths.ToArray() ?? _backend.ApplicationPaths.ToArray(),
            [], [], [], []);
    }

    private RecoveryResult RestoreLocked(HideRecoveryRecord record)
    {
        var all = _store.LoadAll().Where(r => SameInstall(r.Install, _install)).ToArray();
        var others = all.Where(r => !SameSession(r.Session, record.Session)).ToArray();
        string[] ownedBlocked = record.OwnedBlockedIds.ToArray();
        string[] ownedApps = record.OwnedApplicationPaths.ToArray();
        string? failure = null;

        foreach (string id in ownedBlocked)
        {
            var owners = others.Where(r => Contains(r.RequestedBlockedIds, id)).ToArray();
            if (owners.Length > 0)
            {
                var receiver = owners[0];
                _store.Save(receiver with { OwnedBlockedIds = AddDistinct(receiver.OwnedBlockedIds, id) });
                ownedBlocked = Remove(ownedBlocked, id);
                continue;
            }
            try
            {
                if (Contains(_backend.BlockedInstanceIds, id))
                    _backend.RemoveBlockedInstanceId(id);
                ownedBlocked = Remove(ownedBlocked, id);
            }
            catch (Exception ex) { failure ??= ex.Message; }
        }

        foreach (string path in ownedApps)
        {
            var owners = others.Where(r => Contains(r.RequestedApplicationPaths, path)).ToArray();
            if (owners.Length > 0)
            {
                var receiver = owners[0];
                _store.Save(receiver with { OwnedApplicationPaths = AddDistinct(receiver.OwnedApplicationPaths, path) });
                ownedApps = Remove(ownedApps, path);
                continue;
            }
            try
            {
                if (Contains(_backend.ApplicationPaths, path))
                    _backend.RemoveApplicationPath(path);
                ownedApps = Remove(ownedApps, path);
            }
            catch (Exception ex) { failure ??= ex.Message; }
        }

        var remaining = record with { OwnedBlockedIds = ownedBlocked, OwnedApplicationPaths = ownedApps };
        bool pendingEntries = ownedBlocked.Length != 0 || ownedApps.Length != 0;
        bool lastSession = others.Length == 0;
        bool pendingActive = remaining.PendingActiveRestore;
        if (!pendingEntries && lastSession && !remaining.OriginalIsActive && remaining.ActiveEnabledByAxisTune)
        {
            bool listsMatchBaseline = SetEquals(_backend.BlockedInstanceIds, remaining.BaselineBlockedIds)
                && SetEquals(_backend.ApplicationPaths, remaining.BaselineApplicationPaths);
            if (!listsMatchBaseline)
            {
                pendingActive = true;
                failure ??= "HidHide lists changed outside this session; global activation restore was deferred.";
            }
            else if (_backend.IsActive)
            {
                try { _backend.IsActive = false; }
                catch (Exception ex) { pendingActive = true; failure ??= ex.Message; }
            }
        }

        if (pendingEntries || pendingActive)
        {
            _store.Save(remaining with { RequestedBlockedIds = [], RequestedApplicationPaths = [], PendingActiveRestore = pendingActive });
            return new RecoveryResult(false, ownedBlocked.Length + ownedApps.Length + (pendingActive ? 1 : 0), failure);
        }

        _store.Clear(record.Session);
        return new RecoveryResult(true);
    }

    private static bool IsSessionAlive(SessionIdentity session)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(session.Pid);
            return process.SessionId == session.SessionId
                && process.StartTime.ToUniversalTime().Ticks == session.StartTimeUtcTicks;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; } // Access denied is uncertainty, not proof of exit.
    }

    private static bool SameInstall(InstallationIdentity a, InstallationIdentity b)
        => string.Equals(a.InstallationId, b.InstallationId, StringComparison.Ordinal)
            && string.Equals(Path.GetFullPath(a.CanonicalInstallRoot), Path.GetFullPath(b.CanonicalInstallRoot), StringComparison.OrdinalIgnoreCase);
    private static bool SameSession(SessionIdentity a, SessionIdentity b)
        => a.Pid == b.Pid && a.SessionId == b.SessionId && a.StartTimeUtcTicks == b.StartTimeUtcTicks
            && string.Equals(a.UserSid, b.UserSid, StringComparison.Ordinal);
    private static bool Contains(IEnumerable<string> values, string value)
        => values.Any(item => string.Equals(item, value, StringComparison.OrdinalIgnoreCase));
    private static bool SetEquals(IEnumerable<string> left, IEnumerable<string> right)
        => new HashSet<string>(left, StringComparer.OrdinalIgnoreCase).SetEquals(right);
    private static string[] AddDistinct(IEnumerable<string> values, string value)
        => Contains(values, value) ? values.ToArray() : values.Append(value).ToArray();
    private static string[] Remove(IEnumerable<string> values, string value)
        => values.Where(item => !string.Equals(item, value, StringComparison.OrdinalIgnoreCase)).ToArray();
}
