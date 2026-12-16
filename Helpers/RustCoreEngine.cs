using System.Runtime.InteropServices;
using System.Text;

namespace SafeDriveCleaner.Helpers;

public static class RustCoreEngine
{
    private const string DllName = "safedrive_core.dll";
    private static readonly Lazy<string?> NativeVersion = new(ProbeEngineInfo);

    public static bool IsAvailable => NativeVersion.Value is not null;
    public static string EngineDescription => NativeVersion.Value ?? "Managed C# fallback (.NET 10)";

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int safedrive_measure_path(
        string pathUtf16,
        out ulong outBytes,
        out uint outFiles,
        out long outLatestFileTime);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int safedrive_sha256_file(
        string pathUtf16,
        [Out] byte[] outHex,
        nuint outCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int safedrive_engine_info(
        [Out] byte[] outBuf,
        nuint outCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int safedrive_hash_paths_parallel(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string pathsUtf8Newline,
        out nint outPtr,
        out nuint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int safedrive_trim_working_set();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void safedrive_free_buffer(nint ptr, nuint len);

    private static string? ProbeEngineInfo()
    {
        try
        {
            var buf = new byte[128];
            int len = safedrive_engine_info(buf, (nuint)buf.Length);
            if (len > 0)
            {
                return Encoding.UTF8.GetString(buf, 0, len);
            }
        }
        catch
        {
            // Fallback gracefully when native DLL is absent.
        }
        return null;
    }

    public static bool TryMeasurePath(string path, out long bytes, out int fileCount, out DateTime lastModified)
    {
        bytes = 0;
        fileCount = 0;
        lastModified = DateTime.MinValue;
        if (!IsAvailable) return false;

        try
        {
            int rc = safedrive_measure_path(path, out ulong uBytes, out uint uFiles, out long fileTime);
            if (rc == 0)
            {
                bytes = uBytes > long.MaxValue ? long.MaxValue : (long)uBytes;
                fileCount = uFiles > int.MaxValue ? int.MaxValue : (int)uFiles;
                lastModified = fileTime > 0 ? DateTime.FromFileTime(fileTime) : DateTime.MinValue;
                return true;
            }
        }
        catch
        {
            // Fall back safely to managed enumeration.
        }
        return false;
    }

    public static bool TryTrimWorkingSet()
    {
        if (!IsAvailable) return false;
        try
        {
            return safedrive_trim_working_set() == 0;
        }
        catch
        {
            return false;
        }
    }

    public static string? TrySha256File(string path)
    {
        if (!IsAvailable) return null;
        try
        {
            var buf = new byte[65];
            int rc = safedrive_sha256_file(path, buf, (nuint)buf.Length);
            if (rc == 0)
            {
                return Encoding.ASCII.GetString(buf, 0, 64);
            }
        }
        catch
        {
            // Fall back safely.
        }
        return null;
    }

    public static Dictionary<string, string>? TryHashFilesParallel(IEnumerable<string> paths)
    {
        if (!IsAvailable) return null;
        var pathList = paths as ICollection<string> ?? paths.ToList();
        if (pathList.Count == 0) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        nint outPtr = 0;
        nuint outLen = 0;
        try
        {
            var joined = string.Join("\n", pathList);
            int rc = safedrive_hash_paths_parallel(joined, out outPtr, out outLen);
            if (rc != 0) return null;

            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (outPtr != 0 && outLen > 0)
            {
                int byteLen = checked((int)outLen);
                var managed = new byte[byteLen];
                Marshal.Copy(outPtr, managed, 0, byteLen);
                var text = Encoding.UTF8.GetString(managed);
                foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    int sep = line.IndexOf('|');
                    if (sep == 64 && sep + 1 < line.Length)
                    {
                        var hash = line[..64];
                        var filePath = line[(sep + 1)..];
                        result[filePath] = hash;
                    }
                }
            }
            return result;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (outPtr != 0)
            {
                try { safedrive_free_buffer(outPtr, outLen); } catch { /* ignore */ }
            }
        }
    }
}
