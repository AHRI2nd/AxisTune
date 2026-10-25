namespace AxisTune.App.Services;

/// <summary>Allocation-free, generation-tagged mailbox for callbacks from a virtual-pad lifetime.</summary>
internal sealed class RumbleEpochMailbox
{
    // Upper 32 bits are the connection epoch; lower 32 bits hold packed motors + 1 (zero = empty).
    private long _state;

    public int BeginEpoch()
    {
        while (true)
        {
            long current = Volatile.Read(ref _state);
            int nextEpoch = unchecked((int)(current >> 32) + 1);
            if (nextEpoch == 0) nextEpoch = 1;
            long next = (long)nextEpoch << 32;
            if (Interlocked.CompareExchange(ref _state, next, current) == current)
                return nextEpoch;
        }
    }

    public void Publish(int epoch, byte large, byte small)
    {
        uint motors = (uint)((large << 8) | small) + 1;
        long replacement = ((long)epoch << 32) | motors;
        while (true)
        {
            long current = Volatile.Read(ref _state);
            if ((int)(current >> 32) != epoch)
                return;
            if (Interlocked.CompareExchange(ref _state, replacement, current) == current)
                return;
        }
    }

    public bool TryTake(out byte large, out byte small)
    {
        while (true)
        {
            long current = Volatile.Read(ref _state);
            uint encodedMotors = (uint)current;
            if (encodedMotors == 0)
            {
                large = 0;
                small = 0;
                return false;
            }

            long cleared = current & unchecked((long)0xFFFFFFFF00000000);
            if (Interlocked.CompareExchange(ref _state, cleared, current) != current)
                continue;

            int motors = (int)(encodedMotors - 1);
            large = (byte)((motors >> 8) & 0xFF);
            small = (byte)(motors & 0xFF);
            return true;
        }
    }
}
