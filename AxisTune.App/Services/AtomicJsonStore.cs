using System.Security.Cryptography;
using System.Text;

namespace AxisTune.App.Services;

public sealed record SaveResult(bool Success, string? Error = null, bool Conflict = false);

/// <summary>Writes one JSON snapshot using a same-directory durable temp file and atomic replacement.</summary>
internal static class AtomicJsonStore
{
    public static async Task<SaveResult> SaveAsync<T>(
        string path,
        T snapshot,
        Func<T, string> serialize,
        string? expectedHash,
        CancellationToken cancellationToken = default)
    {
        string json;
        try { json = serialize(snapshot); }
        catch (Exception ex) { return new(false, ex.Message); }
        return await SaveJsonAsync(path, json, expectedHash, cancellationToken).ConfigureAwait(false);
    }

    internal static Task<SaveResult> SaveJsonAsync(
        string path,
        string json,
        string? expectedHash,
        CancellationToken cancellationToken = default)
        => Task.Run(() => SaveCore(path, json, expectedHash, cancellationToken), cancellationToken);

    internal static string? ComputeFileHash(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch { return null; }
    }

    internal static string ComputeTextHash(string content)
        => Convert.ToHexString(SHA256.HashData(new UTF8Encoding(false).GetBytes(content)));

    internal static string ComputeBytesHash(ReadOnlySpan<byte> content)
        => Convert.ToHexString(SHA256.HashData(content));

    private static SaveResult SaveCore(string path, string json, string? expectedHash, CancellationToken cancellationToken)
    {
        string fullPath;
        string tempPath = string.Empty;
        Mutex? mutex = null;
        bool ownsMutex = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            fullPath = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(fullPath)!;
            Directory.CreateDirectory(directory);
            string mutexName = "Local\\AxisTune.Persistence." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath)));
            mutex = new Mutex(false, mutexName);
            try { ownsMutex = mutex.WaitOne(TimeSpan.FromSeconds(5)); }
            catch (AbandonedMutexException) { ownsMutex = true; }
            if (!ownsMutex) return new(false, "Timed out waiting for another AxisTune process to save this file.", Conflict: true);

            string? currentHash = ComputeFileHash(fullPath);
            if (!string.Equals(currentHash, expectedHash, StringComparison.Ordinal))
                return new(false, "The file changed in another session. Reload it before saving.", Conflict: true);

            byte[] content = new UTF8Encoding(false).GetBytes(json);
            tempPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       16 * 1024, FileOptions.WriteThrough))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(fullPath))
            {
                string firstBackupPath = fullPath + ".bak";
                string? backupPath = File.Exists(firstBackupPath) ? null : firstBackupPath;
                File.Replace(tempPath, fullPath, backupPath);
                tempPath = string.Empty;
            }
            else
            {
                File.Move(tempPath, fullPath);
                tempPath = string.Empty;
            }

            return new(true);
        }
        catch (OperationCanceledException) { return new(false, "Save was cancelled."); }
        catch (Exception ex) { return new(false, ex.Message); }
        finally
        {
            if (tempPath.Length > 0)
            {
                try { File.Delete(tempPath); } catch { }
            }
            if (ownsMutex)
            {
                try { mutex?.ReleaseMutex(); } catch { }
            }
            mutex?.Dispose();
        }
    }
}
