using AxisTune.Core.Profiles;

namespace AxisTune.App.Services;

public enum DocumentLoadStatus
{
    Loaded,
    Missing,
    RecoveredDefault,
    AccessFailed,
    UnsupportedVersion,
}

public sealed record DocumentLoadResult<T>(
    T Value,
    DocumentLoadStatus Status,
    bool CanSave,
    string? Detail = null);

public sealed record ProfileValidationResult(ProfileDocumentDto Document, bool WasModified, string? Detail = null);

public sealed record SettingsValidationResult(AppSettings Settings, bool WasModified, string? Detail = null);
