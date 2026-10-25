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
    private static readonly object PersistenceSync = new();
    private static string? _loadedHash;
    private static PersistenceCoordinator<ProfileDocumentDto>? _persistence;

    public static DocumentLoadResult<ProfileDocumentDto> Load() => LoadFrom(FilePath);

    internal static DocumentLoadResult<ProfileDocumentDto> LoadFrom(string path)
    {
        try
        {
            string json = ReadBounded(path, out string contentHash);
            RememberBaseline(path, contentHash);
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
            RememberBaseline(path, null);
            return new(ProfileSerializer.CreateDefaultDocument(), DocumentLoadStatus.Missing, true);
        }
        catch (DirectoryNotFoundException)
        {
            RememberBaseline(path, null);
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

    public static Task<SaveResult> SaveAsync(ProfileDocumentDto document, CancellationToken cancellationToken = default)
    {
        return GetPersistence().SaveAsync(document, cancellationToken);
    }

    public static Task<SaveResult> FlushPendingAsync(ProfileDocumentDto latestSnapshot, CancellationToken cancellationToken = default)
        => GetPersistence().FlushPendingAsync(latestSnapshot, cancellationToken);

    private const int MaximumDocumentBytes = 4 * 1024 * 1024;

    private static string ReadBounded(string path, out string contentHash)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumDocumentBytes)
            throw new InvalidDataException("Profile document exceeds the 4 MiB limit.");
        byte[] buffer = new byte[checked((int)stream.Length)];
        stream.ReadExactly(buffer);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Profile document changed while being read or exceeds the 4 MiB limit.");
        contentHash = AtomicJsonStore.ComputeBytesHash(buffer);
        return new UTF8Encoding(false, true).GetString(buffer);
    }

    private static void RememberBaseline(string path, string? contentHash)
    {
        if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(FilePath), StringComparison.OrdinalIgnoreCase)) return;
        lock (PersistenceSync) _loadedHash = contentHash;
    }

    private static PersistenceCoordinator<ProfileDocumentDto> GetPersistence()
    {
        lock (PersistenceSync)
            return _persistence ??= new PersistenceCoordinator<ProfileDocumentDto>(
                FilePath,
                document =>
                {
                    document.SchemaVersion = ProfileValidator.CurrentSchemaVersion;
                    return JsonSerializer.Serialize(document, ProfileJsonContext.Default.ProfileDocumentDto);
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
