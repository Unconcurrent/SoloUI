namespace SoloUI.Platform.Linux;

internal static class LinuxPollDeadline
{
    internal static int Milliseconds(TimeProvider time, long deadline)
    {
        if (deadline == long.MaxValue)
        {
            return -1;
        }

        long now = time.GetTimestamp();
        if (deadline <= now)
        {
            return 0;
        }

        // Round up: a fractional millisecond must not become an early timeout.
        Int128 duration = (Int128)deadline - now;
        Int128 milliseconds = (duration * 1000 + time.TimestampFrequency - 1) / time.TimestampFrequency;
        return (int)Int128.Min(int.MaxValue, milliseconds);
    }
}
