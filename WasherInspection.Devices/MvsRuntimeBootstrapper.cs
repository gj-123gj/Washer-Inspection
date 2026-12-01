#if HIK_MVS
using System.Runtime.InteropServices;
using MvCameraControl;

namespace WasherInspectionCodex.Devices;

internal static class MvsRuntimeBootstrapper
{
    private static readonly object Sync = new();
    private static nint _nativeHandle;
    private static int _referenceCount;

    public static string? NativeRuntimeDirectory { get; private set; }
    public static string? SdkVersion { get; private set; }

    public static void Acquire()
    {
        lock (Sync)
        {
            if (_referenceCount++ > 0) return;
            try
            {
                if (!Environment.Is64BitProcess)
                    throw new PlatformNotSupportedException("海康 MVS 真机模块要求 x64 进程，当前进程不是 64 位。");

                var nativeLibrary = FindNativeLibrary();
                NativeRuntimeDirectory = Path.GetDirectoryName(nativeLibrary)!;
                PrependProcessPath(NativeRuntimeDirectory);
                _nativeHandle = NativeLibrary.Load(nativeLibrary);

                var result = SDKSystem.Initialize();
                if (result != MvError.MV_OK)
                    throw new InvalidOperationException($"MVS SDK 全局初始化失败，错误码 0x{result:X8}。");
                SdkVersion = SDKSystem.GetSDKVersion();
            }
            catch
            {
                _referenceCount = 0;
                if (_nativeHandle != 0) { NativeLibrary.Free(_nativeHandle); _nativeHandle = 0; }
                throw;
            }
        }
    }

    public static void Release()
    {
        lock (Sync)
        {
            if (_referenceCount == 0 || --_referenceCount > 0) return;
            try { SDKSystem.Finalize(); }
            finally
            {
                if (_nativeHandle != 0) { NativeLibrary.Free(_nativeHandle); _nativeHandle = 0; }
                NativeRuntimeDirectory = null;
                SdkVersion = null;
            }
        }
    }

    private static string FindNativeLibrary()
    {
        const string fileName = "MvCameraControl.dll";
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Common Files", "MVS", "Runtime", "Win64_x64", fileName),
            @"D:\MVS\Runtime\Win64_x64\MvCameraControl.dll"
        };
        var pathValue = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        candidates.AddRange(pathValue.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(directory => Path.Combine(directory, fileName)));
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new DllNotFoundException("未找到海康 MVS x64 原生运行库 MvCameraControl.dll。已检查 Common Files\\MVS\\Runtime\\Win64_x64 和当前 PATH。");
    }

    private static void PrependProcessPath(string directory)
    {
        var current = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        if (!current.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(directory, StringComparer.OrdinalIgnoreCase))
            Environment.SetEnvironmentVariable("PATH", directory + ";" + current);
    }
}
#endif
