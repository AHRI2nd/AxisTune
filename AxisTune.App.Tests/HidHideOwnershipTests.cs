using AxisTune.Output.HidHide;

namespace AxisTune.App.Tests;

public sealed class HidHideOwnershipTests
{
    private static readonly InstallationIdentity Install = new("axistune-test", "C:\\AxisTune");

    [Fact]
    public void Restore_PreservesPreexistingActiveStateAndExternalEntries()
    {
        var backend = new FakeHidHide { IsActive = true };
        backend.Blocked.Add("external-device");
        backend.Applications.Add("C:\\OtherRemapper.exe");
        var store = new MemoryRecoveryStore();
        var coordinator = Create(store, backend, "session-a");

        coordinator.EnsureWhitelisted("C:\\AxisTune\\AxisTune.exe");
        coordinator.HideInstances(["owned-device"]);
        coordinator.Restore();

        Assert.True(backend.IsActive);
        Assert.Contains("external-device", backend.Blocked);
        Assert.Contains("C:\\OtherRemapper.exe", backend.Applications);
        Assert.DoesNotContain("owned-device", backend.Blocked);
        Assert.DoesNotContain("C:\\AxisTune\\AxisTune.exe", backend.Applications);
        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void Restore_RetainsJournalWhenRemovalFails()
    {
        var backend = new FakeHidHide();
        var store = new MemoryRecoveryStore();
        var coordinator = Create(store, backend, "session-a");
        coordinator.HideInstances(["owned-device"]);
        backend.FailRemoveBlocked = true;

        var result = coordinator.Restore();

        Assert.False(result.Completed);
        Assert.Contains("owned-device", backend.Blocked);
        Assert.Single(store.LoadAll());
    }

    [Fact]
    public void Restore_PreservesPreexistingApplicationWhitelist()
    {
        var backend = new FakeHidHide();
        backend.Applications.Add("C:\\AxisTune\\AxisTune.exe");
        var store = new MemoryRecoveryStore();
        var coordinator = Create(store, backend, "session-a");
        coordinator.EnsureWhitelisted("C:\\AxisTune\\AxisTune.exe");

        Assert.True(coordinator.Restore().Completed);
        Assert.Contains("C:\\AxisTune\\AxisTune.exe", backend.Applications);
    }

    [Fact]
    public void PartialAddFailure_LeavesRecoverableIntent()
    {
        var backend = new FakeHidHide { FailAddBlockedValue = "device-b" };
        var store = new MemoryRecoveryStore();
        var coordinator = Create(store, backend, "session-a");
        Assert.Throws<IOException>(() => coordinator.HideInstances(["device-a", "device-b"]));
        Assert.Contains("device-a", backend.Blocked);
        Assert.Single(store.LoadAll());

        Assert.True(coordinator.Restore().Completed);
        Assert.Empty(backend.Blocked);
        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void Restore_DoesNotDisableAfterExternalListChanges()
    {
        var backend = new FakeHidHide();
        var store = new MemoryRecoveryStore();
        var coordinator = Create(store, backend, "session-a");
        coordinator.HideInstances(["owned-device"]);
        backend.Blocked.Add("other-app-device");

        var result = coordinator.Restore();

        Assert.False(result.Completed);
        Assert.True(backend.IsActive);
        Assert.Contains("other-app-device", backend.Blocked);
        Assert.DoesNotContain("owned-device", backend.Blocked);
        Assert.True(store.Load(TestSession("session-a"))!.PendingActiveRestore);
    }

    [Fact]
    public void MultipleSessions_TransferSharedTargetOwnershipToLastSession()
    {
        var backend = new FakeHidHide();
        var store = new MemoryRecoveryStore();
        var first = Create(store, backend, "session-a");
        var second = Create(store, backend, "session-b");
        first.HideInstances(["shared-device"]);
        second.HideInstances(["shared-device"]);

        Assert.True(first.Restore().Completed);
        Assert.Contains("shared-device", backend.Blocked);
        Assert.Single(store.LoadAll());
        Assert.Contains("shared-device", store.LoadAll()[0].OwnedBlockedIds);

        Assert.True(second.Restore().Completed);
        Assert.DoesNotContain("shared-device", backend.Blocked);
        Assert.False(backend.IsActive);
        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void Restore_IsIdempotentWhenSessionHasNoJournal()
    {
        var backend = new FakeHidHide { IsActive = true };
        var coordinator = Create(new MemoryRecoveryStore(), backend, "session-a");

        Assert.True(coordinator.Restore().Completed);
        Assert.True(backend.IsActive);
    }

    [Fact]
    public void FileStore_AtomicallyRoundTripsSeparateSessionRecords()
    {
        string root = Path.Combine(Path.GetTempPath(), "AxisTune-RecoveryTest-" + Guid.NewGuid().ToString("N"));
        var firstSession = TestSession("session-a");
        var secondSession = TestSession("session-b");
        try
        {
            var firstStore = new FileHideRecoveryStore(root, Install, firstSession, enforceAcl: false);
            var secondStore = new FileHideRecoveryStore(root, Install, secondSession, enforceAcl: false);
            var first = EmptyRecord(firstSession) with { RequestedBlockedIds = ["device-a"] };
            var second = EmptyRecord(secondSession) with { RequestedBlockedIds = ["device-b"] };

            using (firstStore.AcquireLock())
            {
                firstStore.Save(first);
                firstStore.Save(first with { RequestedBlockedIds = ["device-a", "device-c"] });
                secondStore.Save(second);
            }

            Assert.Equal(["device-a", "device-c"], firstStore.Load()!.RequestedBlockedIds);
            Assert.Equal(2, firstStore.LoadAll().Count);
            firstStore.Clear();
            Assert.Single(secondStore.LoadAll());
            Assert.Equal(["device-b"], secondStore.Load()!.RequestedBlockedIds);
        }
        finally
        {
            string tempRoot = Path.GetFullPath(Path.GetTempPath());
            string fullRoot = Path.GetFullPath(root);
            if (fullRoot.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullRoot))
                Directory.Delete(fullRoot, recursive: true);
        }
    }

    [Fact]
    public void ConfigureHide_RequiresDriverReadBackOfAllowlistTargetsAndActiveState()
    {
        var backend = new FakeHidHide();
        var session = TestSession("session-a");
        var store = new MemoryRecoveryStore().For(session);
        var controller = new HidHideController(backend, store, Install, session);

        var result = controller.ConfigureHide("C:\\AxisTune\\AxisTune.exe",
            new HideTargetResolution(HideTargetStatus.Supported, ["device-a"]));

        Assert.Equal(HideApplyStatus.Configured, result.Status);
        Assert.True(controller.IsHiding);
        Assert.True(backend.IsActive);
        Assert.Contains("device-a", backend.Blocked);
    }

    [Fact]
    public void ConfigureHide_ReturnsFailedWhenDriverSilentlyDropsTarget()
    {
        var backend = new FakeHidHide { IgnoreAddedBlockedIds = true };
        var session = TestSession("session-a");
        var store = new MemoryRecoveryStore().For(session);
        var controller = new HidHideController(backend, store, Install, session);

        var result = controller.ConfigureHide("C:\\AxisTune\\AxisTune.exe",
            new HideTargetResolution(HideTargetStatus.Supported, ["device-a"]));

        Assert.Equal(HideApplyStatus.Failed, result.Status);
        Assert.False(controller.IsHiding);
        Assert.False(backend.IsActive);
    }

    [Fact]
    public void IsHiding_RemainsTrueWhenRestoreCannotRemoveOwnedTarget()
    {
        var backend = new FakeHidHide();
        var session = TestSession("session-a");
        var store = new MemoryRecoveryStore().For(session);
        var controller = new HidHideController(backend, store, Install, session);
        var configured = controller.ConfigureHide("C:\\AxisTune\\AxisTune.exe",
            new HideTargetResolution(HideTargetStatus.Supported, ["device-a"]));
        Assert.Equal(HideApplyStatus.Configured, configured.Status);

        backend.FailRemoveBlocked = true;
        var restore = controller.Restore();

        Assert.False(restore.Completed);
        Assert.Contains("device-a", backend.Blocked);
        Assert.True(controller.IsHiding);
    }

    private static RecoveryCoordinator Create(MemoryRecoveryStore store, FakeHidHide backend, string sessionId)
    {
        var session = TestSession(sessionId);
        return new RecoveryCoordinator(store.For(session), backend, Install, session, static _ => false);
    }

    private static SessionIdentity TestSession(string id)
        => new("S-1-5-21-test", 1, id == "session-a" ? 101 : 102, id == "session-a" ? 1001 : 1002);

    private static HideRecoveryRecord EmptyRecord(SessionIdentity session)
        => new(Install, session, false, false, [], [], [], [], [], []);

    private sealed class MemoryRecoveryStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<string, HideRecoveryRecord> _records = new(StringComparer.Ordinal);
        public IHideRecoveryStore For(SessionIdentity session) => new SessionStore(this, session);
        public IReadOnlyList<HideRecoveryRecord> LoadAll()
        {
            lock (_sync) return _records.Values.ToArray();
        }
        public HideRecoveryRecord? Load(SessionIdentity session)
        {
            lock (_sync) return _records.TryGetValue(Key(session), out var record) ? record : null;
        }
        private void Save(HideRecoveryRecord record)
        {
            lock (_sync) _records[Key(record.Session)] = record;
        }
        private void Clear(SessionIdentity session)
        {
            lock (_sync) _records.Remove(Key(session));
        }
        private static string Key(SessionIdentity s) => $"{s.UserSid}|{s.SessionId}|{s.Pid}|{s.StartTimeUtcTicks}";

        private sealed class SessionStore(MemoryRecoveryStore db, SessionIdentity session) : IHideRecoveryStore
        {
            public HideRecoveryRecord? Load() => db.Load(session);
            public IReadOnlyList<HideRecoveryRecord> LoadAll() => db.LoadAll();
            public void Save(HideRecoveryRecord record) => db.Save(record);
            public void Clear() => db.Clear(session);
            public void Clear(SessionIdentity other) => db.Clear(other);
            public IDisposable AcquireLock() => new LockScope(db._sync);
        }

        private sealed class LockScope : IDisposable
        {
            public LockScope(object sync) { Monitor.Enter(sync); _sync = sync; }
            private readonly object _sync;
            public void Dispose() => Monitor.Exit(_sync);
        }
    }

    private sealed class FakeHidHide : IHideDeviceBackend
    {
        public bool IsInstalled => true;
        public bool IsOperational => true;
        public bool IsActive { get; set; }
        public HashSet<string> Blocked { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Applications { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool FailRemoveBlocked { get; set; }
        public string? FailAddBlockedValue { get; set; }
        public bool IgnoreAddedBlockedIds { get; set; }
        public IReadOnlyList<string> BlockedInstanceIds => Blocked.ToArray();
        public IReadOnlyList<string> ApplicationPaths => Applications.ToArray();
        public void AddBlockedInstanceId(string instanceId)
        {
            if (string.Equals(FailAddBlockedValue, instanceId, StringComparison.OrdinalIgnoreCase))
                throw new IOException("blocked-list addition failed");
            if (!IgnoreAddedBlockedIds) Blocked.Add(instanceId);
        }
        public void RemoveBlockedInstanceId(string instanceId)
        {
            if (FailRemoveBlocked) throw new IOException("blocked-list removal failed");
            Blocked.Remove(instanceId);
        }
        public void AddApplicationPath(string path) => Applications.Add(path);
        public void RemoveApplicationPath(string path) => Applications.Remove(path);
    }
}
