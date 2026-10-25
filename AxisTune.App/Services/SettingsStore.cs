using System.Text;
using System.Text.Json;

namespace AxisTune.App.Services;

/// <summary>%APPDATA%\AxisTune\settings.json 에 앱 설정을 로드/저장.</summary>
public static class SettingsStore
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AxisTune");

    private static readonly string FilePath = Path.Combine(Dir, "settings.json");

    public static DocumentLoadResult<AppSettings> Load() => LoadFrom(FilePath);

    internal static DocumentLoadResult<AppSettings> LoadFrom(string path)
    {
        try
        {
            string json = ReadBounded(path);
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
            return new(new AppSettings { SchemaVersion = SettingsValidator.CurrentSchemaVersion }, DocumentLoadStatus.Missing, true);
        }
        catch (DirectoryNotFoundException)
        {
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

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            settings.SchemaVersion = SettingsValidator.CurrentSchemaVersion;
            string json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings);
            File.WriteAllText(FilePath, json);
        }
        catch
        {
            // 저장 실패는 무시(다음 저장 시 재시도).
        }
    }

    private const int MaximumDocumentBytes = 4 * 1024 * 1024;

    private static string ReadBounded(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumDocumentBytes)
            throw new InvalidDataException("Settings document exceeds the 4 MiB limit.");
        byte[] buffer = new byte[checked((int)stream.Length)];
        stream.ReadExactly(buffer);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Settings document changed while being read or exceeds the 4 MiB limit.");
        return new UTF8Encoding(false, true).GetString(buffer);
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
