using System.Runtime.InteropServices;

namespace Aml.Infra.SharedKernel.Html;

/// <summary>
/// The processor time the calling thread has used: the work it has done, to which other work on a busy machine does not
/// add as it adds to the elapsed time. A budget counted in it gives a page the same answer on a loaded machine as on an
/// idle one. On Windows it moves a scheduler tick (15.6 ms) at a time.
/// </summary>
internal static class ThreadTime
{
    public static TimeSpan Now
    {
        get
        {
            if (OperatingSystem.IsWindows())
                return GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user)
                    ? TimeSpan.FromTicks(kernel + user) // 100 ns units, as a TimeSpan's ticks
                    : throw new InvalidOperationException("GetThreadTimes failed");
            return clock_gettime(OperatingSystem.IsMacOS() ? MacThreadClock : LinuxThreadClock, out var t) == 0
                ? TimeSpan.FromTicks(t.Seconds * TimeSpan.TicksPerSecond + t.Nanoseconds / 100)
                : throw new InvalidOperationException("clock_gettime failed");
        }
    }

    // CLOCK_THREAD_CPUTIME_ID
    private const int LinuxThreadClock = 3, MacThreadClock = 16;

    [StructLayout(LayoutKind.Sequential)]
    private struct Timespec
    {
        public long Seconds;
        public long Nanoseconds;
    }

    [DllImport("kernel32", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetCurrentThread();

    [DllImport("libc")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int clock_gettime(int clock, out Timespec time);
}
