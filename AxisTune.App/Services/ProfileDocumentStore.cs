using System.Text;
using System.Text.Json;
using AxisTune.Core.Profiles;

namespace AxisTune.App.Services;

/// <summary>%APPDATA%\AxisTune\profiles.json 에 다중 프로파일 문서를 로드/저장.</summary>
public static class ProfileDocumentStore
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AxisTune");

    private static readonly string FilePath = Path.Combine(Dir, "profiles.json");

    public static DocumentLoadResult<ProfileDocumentDto> Load() => LoadFrom(FilePath);

    internal static DocumentLoadResult<ProfileDocumentDto> LoadFrom(string path)
    {
        try
        {
            string json = ReadBounded(path);
            var document = JsonSerializer.Deserialize(json, ProfileJsonContext.Default.ProfileDocumentDto);
            if (document?.SchemaVersion is > ProfileValidator.CurrentSchemaVersion)
                return new(ProfileSerializer.CreateDefaultDocument(), DocumentLoadStatus.UnsupportedVersion, false,
                    $"Profile schema {document.SchemaVersion} is newer than supported schema {ProfileValidator.CurrentSchemaVersion}.");

            var validation = ProfileValidator.ValidateAndNormalize(document);
            if (!validation.WasModified)
                return new(validation.Document, DocumentLoadStatus.Loaded, true);

            bool backedUp = TryBackup(path);
            return new(validation.Document, DocumentLoadStatus.RecoveredDefault, backedUp,
                validation.Detail ?? "The profile document contained invalid entries and was normalized.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return new(ProfileSerializer.CreateDefaultDocument(), DocumentLoadStatus.AccessFailed, false, ex.Message);
        }
        catch (FileNotFoundException)
        {
            return new(ProfileSerializer.CreateDefaultDocument(), DocumentLoadStatus.Missing, true);
        }
        catch (DirectoryNotFoundException)
        {
            return new(ProfileSerializer.CreateDefaultDocument(), DocumentLoadStatus.Missing, true);
        }
        catch (IOException ex)
        {
            return new(ProfileSerializer.CreateDefaultDocument(), DocumentLoadStatus.AccessFailed, false, ex.Message);
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException or InvalidDataException)
        {
            bool tooLarge;
            try { tooLarge = new FileInfo(path).Length > MaximumDocumentBytes; }
            catch { tooLarge = true; }
            bool backedUp = !tooLarge && TryBackup(path);
            return new(ProfileSerializer.CreateDefaultDocument(), DocumentLoadStatus.RecoveredDefault, backedUp,
                backedUp ? "The profile document was corrupt; its original was backed up." : "The profile document was corrupt and could not be backed up.");
        }
    }

    public static void Save(ProfileDocumentDto document)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            document.SchemaVersion = ProfileValidator.CurrentSchemaVersion;
            string json = JsonSerializer.Serialize(document, ProfileJsonContext.Default.ProfileDocumentDto);
            File.WriteAllText(FilePath, json);
        }
        catch
        {
            // 저장 실패 무시.
        }
    }

    private const int MaximumDocumentBytes = 4 * 1024 * 1024;

    private static string ReadBounded(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumDocumentBytes)
            throw new InvalidDataException("Profile document exceeds the 4 MiB limit.");
        byte[] buffer = new byte[checked((int)stream.Length)];
        stream.ReadExactly(buffer);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Profile document changed while being read or exceeds the 4 MiB limit.");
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
