using System.Security.Cryptography;
using System.Text;

namespace AxisTune.App.Services;

/// <summary>The mutex is only a discovery hint; the peer is independently verified over IPC.</summary>
internal sealed class InstanceRegistration : IDisposable
{
    private readonly Mutex _mutex;
    public bool IsPrimary { get; }

    public InstanceRegistration(InstanceIdentity identity)
    {
        string key = $"{identity.InstallId}:{identity.UserSid}:{identity.SessionId}";
        string suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];
        _mutex = new Mutex(initiallyOwned: true, $"Local\\AxisTune.Instance.{suffix}", out bool createdNew);
        IsPrimary = createdNew;
    }

    public void Dispose()
    {
        if (IsPrimary)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex.Dispose();
    }
}
