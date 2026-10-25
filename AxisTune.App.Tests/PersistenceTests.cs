using AxisTune.App.Services;

namespace AxisTune.App.Tests;

public sealed class PersistenceTests
{
    [Fact]
    public async Task AtomicReplace_PreservesPreviousContentInOneBackup()
    {
        string directory = NewDirectory();
        string path = Path.Combine(directory, "document.json");
        try
        {
            var first = await AtomicJsonStore.SaveJsonAsync(path, "{\"v\":1}", expectedHash: null);
            Assert.True(first.Success, first.Error);
            string? expectedHash = AtomicJsonStore.ComputeFileHash(path);

            var second = await AtomicJsonStore.SaveJsonAsync(path, "{\"v\":2}", expectedHash);

            Assert.True(second.Success, second.Error);
            Assert.Equal("{\"v\":2}", File.ReadAllText(path));
            Assert.Equal("{\"v\":1}", File.ReadAllText(path + ".bak"));
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task ConcurrentSessionChange_ReturnsConflictAndPreservesExternalContent()
    {
        string directory = NewDirectory();
        string path = Path.Combine(directory, "document.json");
        try
        {
            await AtomicJsonStore.SaveJsonAsync(path, "original", expectedHash: null);
            string? loadedHash = AtomicJsonStore.ComputeFileHash(path);
            File.WriteAllText(path, "external session update");

            var result = await AtomicJsonStore.SaveJsonAsync(path, "stale write", loadedHash);

            Assert.False(result.Success);
            Assert.True(result.Conflict);
            Assert.Equal("external session update", File.ReadAllText(path));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task CoordinatorCoalescesSnapshotsAndExitFlushWritesNewestVersion()
    {
        string directory = NewDirectory();
        string path = Path.Combine(directory, "document.json");
        try
        {
            var coordinator = new PersistenceCoordinator<int>(path, value => value.ToString(), null, TimeSpan.FromMilliseconds(60));
            Task<SaveResult> oldRequest = coordinator.SaveAsync(1);
            Task<SaveResult> latestRequest = coordinator.SaveAsync(2);

            var flush = await coordinator.FlushPendingAsync(3);
            var oldResult = await oldRequest;
            var latestResult = await latestRequest;

            Assert.True(flush.Success, flush.Error);
            Assert.True(oldResult.Success, oldResult.Error);
            Assert.True(latestResult.Success, latestResult.Error);
            Assert.Equal("3", File.ReadAllText(path));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task SerializationFailureLeavesExistingFileUntouched()
    {
        string directory = NewDirectory();
        string path = Path.Combine(directory, "document.json");
        try
        {
            File.WriteAllText(path, "good snapshot");
            string? expectedHash = AtomicJsonStore.ComputeFileHash(path);

            var result = await AtomicJsonStore.SaveAsync(
                path,
                new object(),
                _ => throw new InvalidOperationException("serialization failed"),
                expectedHash);

            Assert.False(result.Success);
            Assert.Equal("good snapshot", File.ReadAllText(path));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static string NewDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"axistune-persistence-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
