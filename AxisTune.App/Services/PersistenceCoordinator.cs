namespace AxisTune.App.Services;

/// <summary>Coalesces immutable serialized snapshots and persists the newest requested version.</summary>
internal sealed class PersistenceCoordinator<T>
{
    private readonly string _path;
    private readonly Func<T, string> _serialize;
    private readonly TimeSpan _debounce;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly object _sync = new();
    private string? _expectedHash;
    private string? _latestJson;
    private long _latestVersion;
    private long _savedVersion;
    private SaveResult _lastResult = new(true);

    public PersistenceCoordinator(string path, Func<T, string> serialize, string? initialHash, TimeSpan? debounce = null)
    {
        _path = path;
        _serialize = serialize;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(400);
        _expectedHash = initialHash;
    }

    public Task<SaveResult> SaveAsync(T snapshot, CancellationToken cancellationToken = default)
    {
        if (!TryQueue(snapshot, out long version, out var failure))
            return Task.FromResult(failure!);
        return PersistAsync(version, _debounce, cancellationToken);
    }

    public Task<SaveResult> FlushPendingAsync(T latestSnapshot, CancellationToken cancellationToken = default)
    {
        if (!TryQueue(latestSnapshot, out long version, out var failure))
            return Task.FromResult(failure!);
        return PersistAsync(version, TimeSpan.Zero, cancellationToken);
    }

    private bool TryQueue(T snapshot, out long version, out SaveResult? failure)
    {
        string json;
        try { json = _serialize(snapshot); }
        catch (Exception ex)
        {
            version = 0;
            failure = new SaveResult(false, ex.Message);
            return false;
        }

        lock (_sync)
        {
            _latestJson = json;
            version = ++_latestVersion;
        }
        failure = null;
        return true;
    }

    private async Task<SaveResult> PersistAsync(long requestedVersion, TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay > TimeSpan.Zero)
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                string json;
                long version;
                string? expectedHash;
                lock (_sync)
                {
                    if (_savedVersion >= requestedVersion) return _lastResult;
                    json = _latestJson!;
                    version = _latestVersion;
                    expectedHash = _expectedHash;
                }

                var result = await AtomicJsonStore.SaveJsonAsync(_path, json, expectedHash, cancellationToken).ConfigureAwait(false);
                lock (_sync)
                {
                    _lastResult = result;
                    if (!result.Success) return result;
                    _expectedHash = AtomicJsonStore.ComputeFileHash(_path);
                    _savedVersion = version;
                    if (_savedVersion >= requestedVersion) return result;
                }
            }
        }
        finally { _writeGate.Release(); }
    }
}
