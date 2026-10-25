using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AxisTune.App.Services;

public sealed record InstanceIdentity(
    int ProcessId,
    long StartTimeUtcTicks,
    string FinalExePath,
    string FileId,
    string UserSid,
    int SessionId,
    string InstallId,
    bool IsElevated,
    uint IntegrityLevel)
{
    public bool IsSameInstallationPeer(InstanceIdentity peer)
        => string.Equals(FinalExePath, peer.FinalExePath, StringComparison.OrdinalIgnoreCase)
           && string.Equals(FileId, peer.FileId, StringComparison.OrdinalIgnoreCase)
           && string.Equals(UserSid, peer.UserSid, StringComparison.Ordinal)
           && SessionId == peer.SessionId
           && string.Equals(InstallId, peer.InstallId, StringComparison.Ordinal);

    public bool CanRequestQuitFrom(InstanceIdentity peer)
        => IsSameInstallationPeer(peer)
           && IsElevated == peer.IsElevated
           && peer.IntegrityLevel >= IntegrityLevel;

    public bool CanAuthenticateServerFrom(InstanceIdentity peer)
        => IsSameInstallationPeer(peer) && peer.IntegrityLevel >= IntegrityLevel;

    public static InstanceIdentity CaptureCurrent()
    {
        using var process = Process.GetCurrentProcess();
        using var windowsIdentity = WindowsIdentity.GetCurrent();
        string sid = windowsIdentity.User?.Value
            ?? throw new InvalidOperationException("The current Windows user has no SID.");
        return Capture(process, sid, windowsIdentity);
    }

    public static bool TryCaptureProcess(int processId, out InstanceIdentity? identity)
    {
        identity = null;
        try { identity = CaptureProcess(processId); return true; }
        catch { return false; }
    }

    internal static InstanceIdentity CaptureProcess(int processId)
    {
        using var process = Process.GetProcessById(processId);
        if (!OpenProcessToken(process.Handle, 0x0008, out var token))
            throw new IOException("Could not open the peer process token.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        using (token)
        using (var windowsIdentity = new WindowsIdentity(token.DangerousGetHandle()))
        {
            string sid = windowsIdentity.User?.Value
                ?? throw new InvalidOperationException("The peer process token has no user SID.");
            return Capture(process, sid, windowsIdentity);
        }
    }

    private static InstanceIdentity Capture(Process process, string sid, WindowsIdentity tokenIdentity)
    {
        string path = Path.GetFullPath(process.MainModule?.FileName
            ?? throw new InvalidOperationException("The process image path is unavailable."));
        (path, string fileId) = GetFileIdentity(path);
        string installMaterial = path.ToUpperInvariant();
        string installId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(installMaterial)))[..32];
        bool elevated = GetIsElevated(tokenIdentity);
        return new InstanceIdentity(
            process.Id,
            process.StartTime.ToUniversalTime().Ticks,
            path,
            fileId,
            sid,
            process.SessionId,
            installId,
            elevated,
            GetIntegrityLevel(tokenIdentity));
    }

    private static (string FinalPath, string FileId) GetFileIdentity(string path)
    {
        using SafeFileHandle handle = CreateFile(
            path,
            0x80,
            FileShare.Read | FileShare.Write | FileShare.Delete,
            IntPtr.Zero,
            FileMode.Open,
            0,
            IntPtr.Zero);
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info))
            throw new IOException("Could not read the executable file identity.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        var finalPath = new StringBuilder(32768);
        uint pathLength = GetFinalPathNameByHandle(handle, finalPath, (uint)finalPath.Capacity, 0);
        if (pathLength == 0 || pathLength >= finalPath.Capacity)
            throw new IOException("Could not resolve the executable's final path.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        string canonicalPath = finalPath.ToString();
        if (canonicalPath.StartsWith("\\\\?\\UNC\\", StringComparison.OrdinalIgnoreCase))
            canonicalPath = "\\\\" + canonicalPath[8..];
        else if (canonicalPath.StartsWith("\\\\?\\", StringComparison.Ordinal))
            canonicalPath = canonicalPath[4..];

        string fileId = $"{info.VolumeSerialNumber:X8}:{info.FileIndexHigh:X8}{info.FileIndexLow:X8}";
        return (canonicalPath, fileId);
    }

    private static uint GetIntegrityLevel(WindowsIdentity identity)
    {
        const int TokenIntegrityLevel = 25;
        if (!GetTokenInformation(identity.Token, TokenIntegrityLevel, IntPtr.Zero, 0, out int required) || required <= 0)
        {
            int error = Marshal.GetLastWin32Error();
            if (error != 122) throw new IOException("Could not query the process integrity level.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        }

        IntPtr buffer = Marshal.AllocHGlobal(required);
        try
        {
            if (!GetTokenInformation(identity.Token, TokenIntegrityLevel, buffer, required, out _))
                throw new IOException("Could not query the process integrity level.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
            IntPtr sid = Marshal.ReadIntPtr(buffer);
            IntPtr countPointer = GetSidSubAuthorityCount(sid);
            if (countPointer == IntPtr.Zero) throw new IOException("The process integrity SID is invalid.");
            byte count = Marshal.ReadByte(countPointer);
            if (count == 0) throw new IOException("The process integrity SID is empty.");
            IntPtr rid = GetSidSubAuthority(sid, (uint)(count - 1));
            if (rid == IntPtr.Zero) throw new IOException("The process integrity SID is invalid.");
            return unchecked((uint)Marshal.ReadInt32(rid));
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static bool GetIsElevated(WindowsIdentity identity)
    {
        const int TokenElevation = 20;
        IntPtr buffer = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            if (!GetTokenInformation(identity.Token, TokenElevation, buffer, sizeof(int), out _))
                throw new IOException("Could not query the process elevation state.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
            return Marshal.ReadInt32(buffer) != 0;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        FileShare shareMode,
        IntPtr securityAttributes,
        FileMode creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint pathLength, uint flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int tokenInformationClass, IntPtr tokenInformation, int tokenInformationLength, out int returnLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint subAuthorityIndex);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out SafeAccessTokenHandle tokenHandle);
}
