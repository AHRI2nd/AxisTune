using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace AxisTune.Output.HidHide;

/// <summary>Machine-wide, ACL-protected, atomic HidHide recovery journal.</summary>
public sealed class FileHideRecoveryStore : IHideRecoveryStore
{
    private const int MaximumRecordBytes = 1024 * 1024;
    private readonly string _root;
    private readonly InstallationIdentity _install;
    private readonly SessionIdentity _session;
    private readonly bool _enforceAcl;

    public FileHideRecoveryStore(InstallationIdentity install, SessionIdentity session)
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AxisTune", "Recovery"), install, session, true) { }

    internal FileHideRecoveryStore(string root, InstallationIdentity install, SessionIdentity session, bool enforceAcl = true)
    {
        _root = Path.GetFullPath(root ?? throw new ArgumentNullException(nameof(root)));
        _install = install ?? throw new ArgumentNullException(nameof(install));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _enforceAcl = enforceAcl;
    }

    public HideRecoveryRecord? Load() => Load(_session);

    public IReadOnlyList<HideRecoveryRecord> LoadAll()
    {
        EnsureDirectory();
        var records = new List<HideRecoveryRecord>();
        foreach (string path in Directory.EnumerateFiles(_root, "*.json", SearchOption.TopDirectoryOnly))
        {
            RejectReparsePoint(path);
            ValidateFileAcl(path);
            var info = new FileInfo(path);
            if (info.Length is <= 0 or > MaximumRecordBytes)
                throw new InvalidDataException("A recovery journal has an invalid size.");
            byte[] bytes = File.ReadAllBytes(path);
            var record = JsonSerializer.Deserialize<HideRecoveryRecord>(bytes)
                ?? throw new InvalidDataException("A recovery journal is empty or invalid.");
            ValidateRecord(record);
            if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(RecordPath(record.Session)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A recovery journal does not match its protected identity file name.");
            records.Add(record);
        }
        return records;
    }

    public void Save(HideRecoveryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        EnsureDirectory();
        ValidateRecord(record);
        if (!SameInstall(record.Install, _install))
            throw new InvalidDataException("The recovery record belongs to a different installation.");

        string destination = RecordPath(record.Session);
        string temporary = Path.Combine(_root, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.WriteThrough))
            {
                if (_enforceAcl)
                    new FileInfo(temporary).SetAccessControl(CreateProtectedFileSecurity());
                ValidateFileAcl(temporary);
                JsonSerializer.Serialize(stream, record);
                if (stream.Length > MaximumRecordBytes)
                    throw new InvalidDataException("The recovery journal exceeds the size limit.");
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(destination))
            {
                RejectReparsePoint(destination);
                ValidateFileAcl(destination);
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
        }
    }

    public void Clear() => Clear(_session);

    public void Clear(SessionIdentity session)
    {
        EnsureDirectory();
        string path = RecordPath(session);
        if (!File.Exists(path)) return;
        RejectReparsePoint(path);
        ValidateFileAcl(path);
        File.Delete(path);
    }

    public IDisposable AcquireLock()
    {
        EnsureDirectory();
        string path = Path.Combine(_root, "recovery.lock");
        var timer = Stopwatch.StartNew();
        while (true)
        {
            FileStream? stream = null;
            try
            {
                if (File.Exists(path))
                {
                    RejectReparsePoint(path);
                    ValidateFileAcl(path);
                }
                stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite, 1, FileOptions.WriteThrough);
                if (_enforceAcl && stream.Length == 0)
                    new FileInfo(path).SetAccessControl(CreateProtectedFileSecurity());
                ValidateFileAcl(path);
                stream.Lock(0, 1);
                return new FileLockLease(stream);
            }
            catch (IOException) when (timer.Elapsed < TimeSpan.FromSeconds(5))
            {
                stream?.Dispose();
                Thread.Sleep(25);
            }
            catch
            {
                stream?.Dispose();
                throw;
            }
        }
    }

    private sealed class FileLockLease(FileStream stream) : IDisposable
    {
        public void Dispose()
        {
            try { stream.Unlock(0, 1); } catch (IOException) { }
            stream.Dispose();
        }
    }

    private HideRecoveryRecord? Load(SessionIdentity session)
    {
        EnsureDirectory();
        string path = RecordPath(session);
        if (!File.Exists(path)) return null;
        RejectReparsePoint(path);
        ValidateFileAcl(path);
        var info = new FileInfo(path);
        if (info.Length is <= 0 or > MaximumRecordBytes)
            throw new InvalidDataException("The recovery journal has an invalid size.");
        var record = JsonSerializer.Deserialize<HideRecoveryRecord>(File.ReadAllBytes(path))
            ?? throw new InvalidDataException("The recovery journal is empty or invalid.");
        ValidateRecord(record);
        if (!SameSession(record.Session, session) || !SameInstall(record.Install, _install))
            throw new InvalidDataException("The recovery journal identity does not match its protected file name.");
        return record;
    }

    private string RecordPath(SessionIdentity session)
    {
        string identity = string.Join("|", _install.InstallationId, _install.CanonicalInstallRoot,
            session.UserSid, session.SessionId, session.Pid, session.StartTimeUtcTicks);
        string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return Path.Combine(_root, name + ".json");
    }

    private void EnsureDirectory()
    {
        if (!_enforceAcl)
        {
            Directory.CreateDirectory(_root);
            return;
        }

        string? parent = Path.GetDirectoryName(_root);
        if (parent is null) throw new InvalidOperationException("The recovery directory has no parent.");
        EnsureProtectedDirectory(parent);
        if (!Directory.Exists(_root))
            new DirectoryInfo(_root).Create(CreateProtectedDirectorySecurity());
        ValidateDirectoryAcl(_root);
    }

    private static void EnsureProtectedDirectory(string path)
    {
        if (!Directory.Exists(path))
            new DirectoryInfo(path).Create(CreateProtectedDirectorySecurity());
        ValidateDirectoryAcl(path);
    }

    private static DirectorySecurity CreateProtectedDirectorySecurity()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(AdministratorsSid());
        var inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(AdministratorsSid(), FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(SystemSid(), FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        return security;
    }

    private static FileSecurity CreateProtectedFileSecurity()
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(AdministratorsSid());
        security.AddAccessRule(new FileSystemAccessRule(AdministratorsSid(), FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(SystemSid(), FileSystemRights.FullControl, AccessControlType.Allow));
        return security;
    }

    private static void ValidateDirectoryAcl(string path)
    {
        RejectReparsePoint(path);
        var security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        if (!security.AreAccessRulesProtected || !IsTrustedOwner(security.GetOwner(typeof(SecurityIdentifier))))
            throw new UnauthorizedAccessException("The recovery directory owner or protected ACL is not trusted.");
        EnsureNoUntrustedWriteAccess(security.GetAccessRules(true, false, typeof(SecurityIdentifier)));
    }

    private void ValidateFileAcl(string path)
    {
        if (!_enforceAcl) return;
        var security = new FileInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        if (!security.AreAccessRulesProtected || !IsTrustedOwner(security.GetOwner(typeof(SecurityIdentifier))))
            throw new UnauthorizedAccessException("The recovery file owner or protected ACL is not trusted.");
        EnsureNoUntrustedWriteAccess(security.GetAccessRules(true, false, typeof(SecurityIdentifier)));
    }

    private static void EnsureNoUntrustedWriteAccess(AuthorizationRuleCollection rules)
    {
        const FileSystemRights writeRights = FileSystemRights.Write | FileSystemRights.Modify | FileSystemRights.Delete
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | FileSystemRights.DeleteSubdirectoriesAndFiles;
        foreach (FileSystemAccessRule rule in rules)
        {
            if (rule.AccessControlType != AccessControlType.Allow || (rule.FileSystemRights & writeRights) == 0)
                continue;
            var sid = (SecurityIdentifier)rule.IdentityReference;
            if (!sid.Equals(AdministratorsSid()) && !sid.Equals(SystemSid()))
                throw new UnauthorizedAccessException("The recovery directory grants write access to an untrusted principal.");
        }
    }

    private static bool IsTrustedOwner(IdentityReference? owner)
        => owner is SecurityIdentifier sid && (sid.Equals(AdministratorsSid()) || sid.Equals(SystemSid()));
    private static SecurityIdentifier AdministratorsSid() => new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static SecurityIdentifier SystemSid() => new(WellKnownSidType.LocalSystemSid, null);
    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Recovery paths may not be reparse points.");
    }
    private static bool SameInstall(InstallationIdentity a, InstallationIdentity b)
        => string.Equals(a.InstallationId, b.InstallationId, StringComparison.Ordinal)
            && string.Equals(Path.GetFullPath(a.CanonicalInstallRoot), Path.GetFullPath(b.CanonicalInstallRoot), StringComparison.OrdinalIgnoreCase);
    private static bool SameSession(SessionIdentity a, SessionIdentity b)
        => a.Pid == b.Pid && a.SessionId == b.SessionId && a.StartTimeUtcTicks == b.StartTimeUtcTicks
            && string.Equals(a.UserSid, b.UserSid, StringComparison.Ordinal);
    private static void ValidateRecord(HideRecoveryRecord record)
    {
        if (record.Install is null || record.Session is null || string.IsNullOrWhiteSpace(record.Install.InstallationId)
            || string.IsNullOrWhiteSpace(record.Install.CanonicalInstallRoot) || string.IsNullOrWhiteSpace(record.Session.UserSid)
            || record.Session.SessionId < 0 || record.Session.Pid <= 0 || record.Session.StartTimeUtcTicks <= 0)
            throw new InvalidDataException("The recovery journal identity is invalid.");
        if (record.BaselineBlockedIds is null || record.BaselineApplicationPaths is null || record.RequestedBlockedIds is null
            || record.RequestedApplicationPaths is null || record.OwnedBlockedIds is null || record.OwnedApplicationPaths is null
            || record.BaselineBlockedIds.Length > 4096 || record.BaselineApplicationPaths.Length > 4096
            || record.RequestedBlockedIds.Length > 4096 || record.RequestedApplicationPaths.Length > 4096
            || record.OwnedBlockedIds.Length > 4096 || record.OwnedApplicationPaths.Length > 4096)
            throw new InvalidDataException("The recovery journal entry count is invalid.");
    }
}
