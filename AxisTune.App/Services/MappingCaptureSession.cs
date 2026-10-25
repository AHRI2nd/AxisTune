namespace AxisTune.App.Services;

/// <summary>UI-owned capture generation; only the active mapping editor may consume its result.</summary>
internal sealed class MappingCaptureSession
{
    private long _generation;
    private CaptureTicket? _activeTicket;
    private object? _owner;
    private object? _row;

    public CaptureTicket Begin(object owner, object row)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(row);

        var ticket = new CaptureTicket(Interlocked.Increment(ref _generation));
        _owner = owner;
        _row = row;
        _activeTicket = ticket;
        return ticket;
    }

    public CaptureTicket? Invalidate()
    {
        var ticket = _activeTicket;
        _activeTicket = null;
        _owner = null;
        _row = null;
        return ticket;
    }

    public bool TryComplete(CaptureTicket ticket, object owner, object row, object activeOwner)
    {
        if (!ReferenceEquals(owner, activeOwner) ||
            _activeTicket != ticket || !ReferenceEquals(owner, _owner) || !ReferenceEquals(row, _row))
            return false;

        Invalidate();
        return true;
    }
}
