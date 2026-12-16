using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace SafeDriveCleaner.Helpers;

public readonly record struct MemoryTrimResult(long BeforeWorkingSetBytes, long AfterWorkingSetBytes)
{
    public long ReclaimedBytes => Math.Max(0, BeforeWorkingSetBytes - AfterWorkingSetBytes);
}

public static class MemoryManager
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSizeEx(
        nint hProcess,
        nint dwMinimumWorkingSetSize,
        nint dwMaximumWorkingSetSize,
        uint flags);

    /// <summary>
    /// Gets the current process working set (physical RAM usage) in bytes.
    /// </summary>
    public static long GetWorkingSetBytes()
    {
        using var proc = Process.GetCurrentProcess();
        proc.Refresh();
        return proc.WorkingSet64;
    }

    /// <summary>
    /// Formats current physical RAM and managed heap usage for UI display.
    /// </summary>
    public static string GetMemoryFootprintDisplay()
    {
        var workingSetMb = GetWorkingSetBytes() / (1024.0 * 1024.0);
        return $"RAM: {workingSetMb:N0} MB";
    }

    /// <summary>
    /// Compacts the .NET managed heap (including LOH when requested) and trims unused OS working set pages.
    /// </summary>
    public static MemoryTrimResult TrimMemory(bool compactLargeObjectHeap = true)
    {
        long before = GetWorkingSetBytes();

        if (compactLargeObjectHeap)
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }
        else
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
            GC.WaitForPendingFinalizers();
        }

        if (!RustCoreEngine.TryTrimWorkingSet())
        {
            try
            {
                using var proc = Process.GetCurrentProcess();
                SetProcessWorkingSetSizeEx(proc.Handle, -1, -1, 0);
            }
            catch
            {
                // Safe fallback if OS rejects working set trim in restricted contexts.
            }
        }

        long after = GetWorkingSetBytes();
        return new MemoryTrimResult(before, after);
    }
}
