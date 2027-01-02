using System.Runtime.InteropServices;
using Aml.Infra.SharedKernel.Html;

namespace Aml.Tests;

public static class ThreadWork
{
    public static long Count => OperatingSystem.IsWindows() ? Cycles() : ThreadTime.Now.Ticks;

    public static TimeSpan Within(TimeSpan limit, Action work)
    {
        var started = ThreadTime.Now;
        work();
        var took = ThreadTime.Now - started;
        Assert.True(took < limit, $"took {took} of processor time");
        return took;
    }

    private static long Cycles() => QueryThreadCycleTime(GetCurrentThread(), out var cycles) ? (long)cycles : throw new InvalidOperationException("QueryThreadCycleTime failed");

    [DllImport("kernel32", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);

    [DllImport("kernel32")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetCurrentThread();
}
