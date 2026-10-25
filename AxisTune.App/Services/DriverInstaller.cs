using System.Diagnostics;

namespace AxisTune.App.Services;

public enum DriverKind
{
    ViGEmBus,
    HidHide,
}

/// <summary>
/// Opens official driver release pages. In-app execution is disabled until an exact
/// package version, SHA-256, and publisher have been independently verified and pinned.
/// </summary>
public static class DriverInstaller
{
    private static string Repo(DriverKind kind) => kind switch
    {
        DriverKind.ViGEmBus => "nefarius/ViGEmBus",
        DriverKind.HidHide => "nefarius/HidHide",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static string ReleasesPage(DriverKind kind)
        => $"https://github.com/{Repo(kind)}/releases/latest";

    public static void OpenReleasesPage(DriverKind kind) => OpenUrl(ReleasesPage(kind));

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // 브라우저 실행 실패는 무시.
        }
    }

    /// <summary>
    /// No driver installer package is currently approved for in-app execution.
    /// Returning false makes the UI open the vendor's fixed official release page.
    /// </summary>
    public static Task<bool> DownloadAndRunAsync(
        DriverKind kind, Action<string> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(progress);
        _ = Repo(kind); // Reject unknown enum values instead of silently routing them.
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }
}
