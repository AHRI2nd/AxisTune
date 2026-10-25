using System.Text;
using System.Text.Json;

namespace AxisTune.App.Services;

/// <summary>%APPDATA%\AxisTune\settings.json 에 앱 설정을 로드/저장.</summary>
public static class SettingsStore
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AxisTune");

    private static readonly string FilePath = Path.Combine(Dir, "settings.json");
    private static readonly object PersistenceSync = new();
    private static string? _loadedHash;
    private static PersistenceCoordinator<AppSettings>? _persistence;

    public static DocumentLoadResult<AppSettings> Load() => LoadFrom(FilePath);

    internal static DocumentLoadResult<AppSettings> LoadFrom(string path)
    {
        try
        {
            string json = ReadBounded(path, out string contentHash);
            RememberBaseline(path, contentHash);
            var settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings);
            if (settings?.SchemaVersion is > SettingsValidator.CurrentSchemaVersion)
                return new(new AppSettings(), DocumentLoadStatus.UnsupportedVersion, false,
                    $"Settings schema {settings.SchemaVersion} is newer than supported schema {SettingsValidator.CurrentSchemaVersion}.");

            var validation = SettingsValidator.ValidateAndNormalize(settings);
            if (!validation.WasModified)
                return new(validation.Settings, DocumentLoadStatus.Loaded, true);

            bool backedUp = TryBackup(path);
            return new(validation.Settings, DocumentLoadStatus.RecoveredDefault, backedUp,
                validation.Detail ?? "Settings contained invalid values and were normalized.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return new(new AppSettings(), DocumentLoadStatus.AccessFailed, false, ex.Message);
        }
        catch (FileNotFoundException)
        {
            RememberBaseline(path, null);
            return new(new AppSettings { SchemaVersion = SettingsValidator.CurrentSchemaVersion }, DocumentLoadStatus.Missing, true);
        }
        catch (DirectoryNotFoundException)
        {
            RememberBaseline(path, null);
            return new(new AppSettings { SchemaVersion = SettingsValidator.CurrentSchemaVersion }, DocumentLoadStatus.Missing, true);
        }
        catch (IOException ex)
        {
            return new(new AppSettings(), DocumentLoadStatus.AccessFailed, false, ex.Message);
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException or InvalidDataException)
        {
            bool backedUp = false;
            try
            {
                if (new FileInfo(path).Length <= MaximumDocumentBytes)
                    backedUp = TryBackup(path);
            }
            catch { }
            return new(new AppSettings(), DocumentLoadStatus.RecoveredDefault, backedUp,
                backedUp ? "The settings document was corrupt; its original was backed up." : "The settings document was corrupt and could not be backed up.");
        }
    }

    public static Task<SaveResult> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        return GetPersistence().SaveAsync(settings, cancellationToken);
    }

    public static Task<SaveResult> FlushPendingAsync(AppSettings latestSnapshot, CancellationToken cancellationToken = default)
        => GetPersistence().FlushPendingAsync(latestSnapshot, cancellationToken);

    private const int MaximumDocumentBytes = 4 * 1024 * 1024;

    private static string ReadBounded(string path, out string contentHash)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumDocumentBytes)
            throw new InvalidDataException("Settings document exceeds the 4 MiB limit.");
        byte[] buffer = new byte[checked((int)stream.Length)];
        stream.ReadExactly(buffer);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Settings document changed while being read or exceeds the 4 MiB limit.");
        contentHash = AtomicJsonStore.ComputeBytesHash(buffer);
        return new UTF8Encoding(false, true).GetString(buffer);
    }

    private static void RememberBaseline(string path, string? contentHash)
    {
        if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(FilePath), StringComparison.OrdinalIgnoreCase)) return;
        lock (PersistenceSync) _loadedHash = contentHash;
    }

    private static PersistenceCoordinator<AppSettings> GetPersistence()
    {
        lock (PersistenceSync)
            return _persistence ??= new PersistenceCoordinator<AppSettings>(
                FilePath,
                settings =>
                {
                    settings.SchemaVersion = SettingsValidator.CurrentSchemaVersion;
                    return JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings);
                },
                _loadedHash);
    }

    private static bool TryBackup(string path)
    {
        try
        {
            string backup = $"{path}.corrupt-{DateTime.UtcNow:yyyyMMddTHHmmssfff}-{Guid.NewGuid():N}.bak";
            File.Copy(path, backup, overwrite: false);
            return true;
        }
        catch { return false; }
    }
}
