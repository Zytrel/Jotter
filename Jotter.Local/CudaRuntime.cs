using Jotter.Core;

namespace Jotter.Local;

/// <summary>Checks that the CUDA 12 runtime DLLs the GPU build of Whisper depends on can be found (NVIDIA driver alone is not enough).</summary>
public static class CudaRuntime
{
    public static readonly string[] RequiredDlls = ["cudart64_12.dll", "cublas64_12.dll", "cublasLt64_12.dll"];

    /// <summary>The app folder, PATH entries and CUDA_PATH\bin: where Windows would look for the DLLs.</summary>
    public static IEnumerable<string> SearchDirectories()
    {
        yield return AppContext.BaseDirectory;
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) yield return d.Trim('"');
        var cuda = Environment.GetEnvironmentVariable("CUDA_PATH");
        if (!string.IsNullOrEmpty(cuda)) { yield return Path.Combine(cuda, "bin"); yield return Path.Combine(cuda, "bin", "x64"); }
    }

    public static IReadOnlyList<string> FindMissing(IEnumerable<string> directories)
    {
        var dirs = directories.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return RequiredDlls.Where(dll => !dirs.Any(d => { try { return File.Exists(Path.Combine(d, dll)); } catch { return false; } })).ToList();
    }

    public static string Explain(IReadOnlyList<string> missing) =>
        $"the CUDA 12 runtime is not installed on this PC (missing: {string.Join(", ", missing)}). Install the NVIDIA CUDA Toolkit 12.x, " +
        "or copy these DLLs next to Jotter.App.exe. (CUDA 13 does not work with older cards; an installed CUDA 8 does not help.) " +
        "Download: " + ArchiveUrl;

    public const string ArchiveUrl = "https://developer.nvidia.com/cuda-toolkit-archive";
}
