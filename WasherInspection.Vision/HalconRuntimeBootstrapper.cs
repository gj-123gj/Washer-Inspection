using System.Runtime.InteropServices;

namespace WasherInspectionCodex.Vision;

public static class HalconRuntimeBootstrapper
{
    private static readonly object Gate = new();
    private static nint _handle;
    public static string? LoadedLibraryPath { get; private set; }

    public static void EnsureLoaded()
    {
        if (_handle != 0) return;
        lock (Gate)
        {
            if (_handle != 0) return;
            var candidates = CandidateRoots().Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(root => Path.Combine(root, "bin", "x64-win64", "halcon.dll")).ToArray();
            var library = candidates.FirstOrDefault(File.Exists);
            if (library is null)
                throw new DllNotFoundException("未找到 HALCON x64 原生运行库 halcon.dll。请安装 HALCON 25.11 x64，并设置 HALCONROOT/HALCONARCH 或将 bin\\x64-win64 加入 PATH。检查过：" + string.Join("; ", candidates));
            var directory = Path.GetDirectoryName(library)!;
            var currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            if (!currentPath.Split(';').Contains(directory, StringComparer.OrdinalIgnoreCase))
                Environment.SetEnvironmentVariable("PATH", directory + ";" + currentPath);
            _handle = NativeLibrary.Load(library);
            LoadedLibraryPath = library;
        }
    }

    private static IEnumerable<string> CandidateRoots()
    {
        var configured = Environment.GetEnvironmentVariable("HALCONROOT");
        if (!string.IsNullOrWhiteSpace(configured)) yield return configured;
        var mvtec = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MVTec");
        yield return Path.Combine(mvtec, "HALCON-25.11-Progress");
        if (Directory.Exists(mvtec))
            foreach (var directory in Directory.EnumerateDirectories(mvtec, "HALCON-*", SearchOption.TopDirectoryOnly).OrderByDescending(x => x))
                yield return directory;
    }
}
