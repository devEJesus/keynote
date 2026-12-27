using System.Runtime.InteropServices;

namespace NetNote.Settings;

/// <summary>How long the person has been away from the computer (no keys, no mouse), in any program.</summary>
public interface IIdleSource
{
    /// <summary>Time since the last key or mouse movement; null when this system can't tell.</summary>
    TimeSpan? GetIdleTime();
}

/// <summary>Windows: asks the system when the last input was (user32's GetLastInputInfo).</summary>
public sealed partial class WindowsIdleSource : IIdleSource
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time; // the tick count (ms) of the last input
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInputInfo info);

    public TimeSpan? GetIdleTime()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
            return null;

        // Both are 32-bit tick counts that wrap around every 49 days: subtracting as unsigned handles that
        return TimeSpan.FromMilliseconds((uint)Environment.TickCount - info.Time);
    }
}

/// <summary>Systems without a way to ask: the timer doesn't offer to remove idle time there.</summary>
public sealed class NoIdleSource : IIdleSource
{
    public TimeSpan? GetIdleTime() => null;
}
